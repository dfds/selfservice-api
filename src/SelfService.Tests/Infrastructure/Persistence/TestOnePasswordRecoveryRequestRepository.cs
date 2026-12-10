using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Persistence;

// Against the migrated Postgres schema: the conditional updates and the timestamp round trip.
public class TestOnePasswordRecoveryRequestRepository
{
    private static readonly DateTime RequestedAt = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static UserId NewUser() => UserId.Parse($"op-recovery-{Guid.NewGuid():N}@dfds.com");

    private static OnePasswordRecoveryRequest Request(UserId userId, DateTime requestedAt, string? account = null) =>
        new(Guid.NewGuid(), userId, account ?? Guid.NewGuid().ToString("N"), userId.ToString(), requestedAt);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task round_trips_and_prefers_an_open_request_over_a_newer_failure()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var repository = new OnePasswordRecoveryRequestRepository(db);
        var userId = NewUser();
        var older = Request(userId, RequestedAt.AddDays(-1));
        var latest = Request(userId, RequestedAt);

        Assert.True(await repository.TryAdd(older, default));
        db.OnePasswordRecoveryRequests.Add(latest);
        await db.SaveChangesAsync();
        await repository.TryMarkAs(latest.Id, OnePasswordRecoveryStatus.Failed, RequestedAt);

        var found = await repository.FindCurrent(userId);
        Assert.Equal(older.Id, found!.Id);
        Assert.Equal(older.RequestedAt, found.RequestedAt);
        Assert.Equal(DateTimeKind.Utc, found.RequestedAt.Kind);
        Assert.Equal(OnePasswordRecoveryStatus.Started, found.Status);
        Assert.Equal(userId, found.UserId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task concurrent_begins_from_different_callers_can_open_only_one_row_for_the_account()
    {
        await using var firstFactory = new ExternalDatabaseFactory();
        await using var secondFactory = new ExternalDatabaseFactory();
        var first = new OnePasswordRecoveryRequestRepository(await firstFactory.CreateDbContext());
        var second = new OnePasswordRecoveryRequestRepository(await secondFactory.CreateDbContext());
        var account = Guid.NewGuid().ToString("N");
        var results = await Task.WhenAll(
            first.TryAdd(Request(NewUser(), RequestedAt, account), default),
            second.TryAdd(Request(NewUser(), RequestedAt, account), default)
        );
        Assert.Single(results, allowed => allowed);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task concurrent_completions_have_one_owner_and_a_stale_check_cannot_close_the_request()
    {
        await using var firstFactory = new ExternalDatabaseFactory();
        await using var secondFactory = new ExternalDatabaseFactory();
        var first = new OnePasswordRecoveryRequestRepository(await firstFactory.CreateDbContext());
        var second = new OnePasswordRecoveryRequestRepository(await secondFactory.CreateDbContext());
        var request = Request(NewUser(), RequestedAt);
        Assert.True(await first.TryAdd(request, default));

        var firstAttempt = Guid.NewGuid();
        var secondAttempt = Guid.NewGuid();
        var deadline = RequestedAt.AddMinutes(5);
        var claims = await Task.WhenAll(
            first.TryClaimCompletionLease(request.Id, null, firstAttempt, RequestedAt, deadline),
            second.TryClaimCompletionLease(request.Id, null, secondAttempt, RequestedAt, deadline)
        );

        Assert.Single(claims, claimed => claimed);
        var ownerAttempt = claims[0] ? firstAttempt : secondAttempt;
        var otherAttempt = claims[0] ? secondAttempt : firstAttempt;
        Assert.False(await second.TryMarkAs(request.Id, OnePasswordRecoveryStatus.Closed, RequestedAt));
        Assert.False(
            await second.TryMarkAsUnderLease(request.Id, otherAttempt, OnePasswordRecoveryStatus.Completed, RequestedAt)
        );
        Assert.True(
            await first.TryMarkAsUnderLease(request.Id, ownerAttempt, OnePasswordRecoveryStatus.Completed, RequestedAt)
        );
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task finish_moves_only_a_started_request()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var repository = new OnePasswordRecoveryRequestRepository(db);
        var request = Request(NewUser(), RequestedAt);
        Assert.True(await repository.TryAdd(request, default));
        await repository.RecordError(request.Id, "op-mgmt unavailable (502)");

        Assert.True(
            await repository.TryMarkAs(
                request.Id,
                OnePasswordRecoveryStatus.Completed,
                RequestedAt.AddMinutes(2),
                OnePasswordRecoveryCompletedBy.Job
            )
        );
        Assert.False(
            await repository.TryMarkAs(
                request.Id,
                OnePasswordRecoveryStatus.Completed,
                RequestedAt.AddMinutes(3),
                OnePasswordRecoveryCompletedBy.Portal
            )
        );
        await repository.RecordError(request.Id, "ignored once finished");

        var stored = await db.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, stored.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Job, stored.CompletedBy);
        Assert.Equal(RequestedAt.AddMinutes(2), stored.CompletedAt);
        Assert.Equal("op-mgmt unavailable (502)", stored.Error);
        Assert.DoesNotContain(await repository.GetDue(RequestedAt, 100, default), r => r.Id == request.Id);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task finish_with_an_error_replaces_the_last_one()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var repository = new OnePasswordRecoveryRequestRepository(db);
        var request = Request(NewUser(), RequestedAt);
        Assert.True(await repository.TryAdd(request, default));
        await repository.RecordError(request.Id, "op-mgmt unavailable (502)");

        await repository.TryMarkAs(
            request.Id,
            OnePasswordRecoveryStatus.Failed,
            RequestedAt,
            error: "1Password state SUSPENDED"
        );

        var stored = await db.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, stored.Status);
        Assert.Equal("1Password state SUSPENDED", stored.Error);
        Assert.Null(stored.CompletedBy);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task confirm_sets_the_timestamps_once_and_only_on_a_started_request()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var repository = new OnePasswordRecoveryRequestRepository(db);
        var request = Request(NewUser(), RequestedAt);
        var finished = Request(NewUser(), RequestedAt);
        Assert.True(await repository.TryAdd(request, default));
        Assert.True(await repository.TryAdd(finished, default));
        await repository.TryMarkAs(finished.Id, OnePasswordRecoveryStatus.Failed, RequestedAt);
        var lastAuth = RequestedAt.AddDays(-1);

        Assert.True(await repository.Confirm(request.Id, RequestedAt.AddMinutes(1), lastAuth, RequestedAt));
        Assert.False(await repository.Confirm(request.Id, RequestedAt.AddMinutes(2), lastAuth, RequestedAt));
        Assert.False(await repository.Confirm(finished.Id, RequestedAt.AddMinutes(1), lastAuth, RequestedAt));

        var stored = await db.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        Assert.Equal(RequestedAt.AddMinutes(1), stored.ConfirmedAt);
        Assert.Equal(DateTimeKind.Utc, stored.ConfirmedAt!.Value.Kind);
        Assert.Equal(lastAuth, stored.LastAuthAt);
        Assert.Equal(RequestedAt, stored.BeginUpdatedAt);
        Assert.Null(
            (await db.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == finished.Id)).ConfirmedAt
        );
    }
}
