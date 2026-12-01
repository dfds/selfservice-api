using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Persistence;

// Against the migrated Postgres schema: the conditional updates and the timestamp round trip.
public class TestOnePasswordRecoveryRequestRepository
{
    private static readonly DateTime RequestedAt = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static UserId NewUser() => UserId.Parse($"op-recovery-{Guid.NewGuid():N}@dfds.com");

    private static OnePasswordRecoveryRequest Request(UserId userId, DateTime requestedAt) =>
        new(Guid.NewGuid(), userId, "ABCDEFGHIJKLMNOPQRSTUVWXYZ", userId.ToString(), requestedAt);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task round_trips_and_finds_the_latest_request()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var repository = new OnePasswordRecoveryRequestRepository(db);
        var userId = NewUser();
        var older = Request(userId, RequestedAt.AddDays(-1));
        var latest = Request(userId, RequestedAt);

        await repository.Add(older);
        await repository.Add(latest);

        var found = await repository.FindLatest(userId);
        Assert.Equal(latest.Id, found!.Id);
        Assert.Equal(RequestedAt, found.RequestedAt);
        Assert.Equal(DateTimeKind.Utc, found.RequestedAt.Kind);
        Assert.Equal(OnePasswordRecoveryStatus.Started, found.Status);
        Assert.Equal(userId, found.UserId);
        Assert.Contains(await repository.GetStarted(), r => r.Id == older.Id);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task finish_moves_only_a_started_request()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var repository = new OnePasswordRecoveryRequestRepository(db);
        var request = Request(NewUser(), RequestedAt);
        await repository.Add(request);
        await repository.RecordError(request.Id, "op-mgmt unavailable (502)");

        Assert.True(
            await repository.Finish(
                request.Id,
                OnePasswordRecoveryStatus.Completed,
                RequestedAt.AddMinutes(2),
                OnePasswordRecoveryCompletedBy.Job
            )
        );
        Assert.False(
            await repository.Finish(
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
        Assert.DoesNotContain(await repository.GetStarted(), r => r.Id == request.Id);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task finish_with_an_error_replaces_the_last_one()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var repository = new OnePasswordRecoveryRequestRepository(db);
        var request = Request(NewUser(), RequestedAt);
        await repository.Add(request);
        await repository.RecordError(request.Id, "op-mgmt unavailable (502)");

        await repository.Finish(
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
        await repository.Add(request);
        await repository.Add(finished);
        await repository.Finish(finished.Id, OnePasswordRecoveryStatus.Failed, RequestedAt);
        var lastAuth = RequestedAt.AddDays(-1);

        Assert.True(await repository.Confirm(request.Id, RequestedAt.AddMinutes(1), lastAuth));
        Assert.False(await repository.Confirm(request.Id, RequestedAt.AddMinutes(2), null));
        Assert.False(await repository.Confirm(finished.Id, RequestedAt.AddMinutes(1), lastAuth));

        var stored = await db.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        Assert.Equal(RequestedAt.AddMinutes(1), stored.ConfirmedAt);
        Assert.Equal(DateTimeKind.Utc, stored.ConfirmedAt!.Value.Kind);
        Assert.Equal(lastAuth, stored.LastAuthAt);
        Assert.Null(
            (await db.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == finished.Id)).ConfirmedAt
        );
    }
}
