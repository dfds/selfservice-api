using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SelfService.Application;
using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Infrastructure.OnePassword;
using SelfService.Infrastructure.Persistence;
using SelfService.Tests.TestDoubles;

namespace SelfService.Tests.Application;

public class TestOnePasswordRecoveryApplicationService : IAsyncLifetime
{
    private const string Caller = "jane.doe@dfds.com";
    private const string Alias = "jd@dfds.com";
    private const string OpId = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private static readonly DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private readonly InMemoryDatabaseFactory _databaseFactory = new();
    private readonly FakeOpMgmtClient _client = new();
    private SelfServiceDbContext _dbContext = null!;
    private OnePasswordRecoveryRequestRepository _repository = null!;
    private OnePasswordRecoveryApplicationService _service = null!;

    public async Task InitializeAsync()
    {
        _dbContext = await _databaseFactory.CreateSelfServiceDbContext();
        _repository = new OnePasswordRecoveryRequestRepository(_dbContext);
        _service = new OnePasswordRecoveryApplicationService(
            _client,
            new OpMgmtStatusCache(() => Now),
            _repository,
            new SystemTime(() => Now),
            NullLogger<OnePasswordRecoveryApplicationService>.Instance
        );
    }

    public async Task DisposeAsync() => await _databaseFactory.DisposeAsync();

    private static ClaimsPrincipal User(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    private static ClaimsPrincipal Jane() =>
        User((ClaimTypes.Name, Caller), ("preferred_username", Caller), ("email", Alias));

    private static readonly DateTime LastAuth = DateTime.Parse(
        FakeOpMgmtClient.LastAuth,
        null,
        System.Globalization.DateTimeStyles.AdjustToUniversal
    );

    // Confirmed requests carry the default user's last_auth_at as their baseline.
    private async Task<OnePasswordRecoveryRequest> Seed(
        OnePasswordRecoveryStatus status = OnePasswordRecoveryStatus.Started,
        TimeSpan? age = null,
        string? error = null,
        string email = Caller,
        bool confirmed = true
    )
    {
        var requestedAt = Now - (age ?? TimeSpan.FromMinutes(10));
        var request = new OnePasswordRecoveryRequest(
            Guid.NewGuid(),
            UserId.Parse(Caller),
            OpId,
            email,
            requestedAt,
            status,
            error: error,
            confirmedAt: confirmed ? requestedAt : null,
            lastAuthAt: confirmed ? LastAuth : null,
            beginUpdatedAt: confirmed ? requestedAt : null
        );
        _dbContext.OnePasswordRecoveryRequests.Add(request);
        await _dbContext.SaveChangesAsync();
        return request;
    }

    private static readonly OpMgmtResult CompleterFailed = new(
        OpMgmtOutcome.Unavailable,
        502,
        Reason: OpMgmtFailure.Completer
    );

    private static OpMgmtResult Accepted(bool isProtected = false, string? lastAuthAt = FakeOpMgmtClient.LastAuth) =>
        FakeOpMgmtClient.Ok(
            FakeOpMgmtClient.User(
                OnePasswordUserState.RecoveryAccepted,
                isProtected: isProtected,
                updatedAt: Now - TimeSpan.FromMinutes(1),
                lastAuthAt: lastAuthAt
            )
        );

    private static OpMgmtResult InRecovery(string state, DateTime updatedAt) =>
        FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(state, updatedAt: updatedAt));

    private Task<OnePasswordRecoveryRequest> Row(Guid id) =>
        _dbContext.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == id);

    private Task<List<OnePasswordRecoveryRequest>> Rows() =>
        _dbContext.OnePasswordRecoveryRequests.AsNoTracking().ToListAsync();

    // ---- GET ----

    [Fact]
    public async Task service_principal_is_not_found_without_a_lookup()
    {
        var principal = User(("idtyp", "app"), ("oid", "3f0f2f1e-5a4e-4f59-9a55-7d7d1f0b1c2d"), ("email", Caller));

        var view = await _service.GetOwn(principal);

        Assert.Equal(OnePasswordIneligibility.NotFound, view.Reason);
        Assert.Null(view.Account);
        Assert.Empty(_client.ByEmailCalls);
    }

    [Fact]
    public async Task caller_without_a_dfds_address_is_not_found_without_a_lookup()
    {
        var view = await _service.GetOwn(User((ClaimTypes.Name, "guest@contractor.com")));

        Assert.Equal(OnePasswordIneligibility.NotFound, view.Reason);
        Assert.Empty(_client.ByEmailCalls);
    }

    [Fact]
    public async Task each_address_is_tried_until_one_matches()
    {
        _client.ByEmail[Alias] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(email: Alias));

        var view = await _service.GetOwn(Jane());

        Assert.True(view.Eligible);
        Assert.Equal(Alias, view.Account!.Email);
        Assert.Equal(new[] { (Caller, Caller), (Alias, Caller) }, _client.ByEmailCalls);
    }

    [Fact]
    public async Task no_matching_account_is_not_found()
    {
        var view = await _service.GetOwn(Jane());

        Assert.Equal(OnePasswordIneligibility.NotFound, view.Reason);
        Assert.Null(view.Account);
    }

    [Fact]
    public async Task op_mgmt_failing_without_a_match_is_unavailable()
    {
        _client.ByEmail[Caller] = OpMgmtResult.Unavailable(502);

        var view = await _service.GetOwn(Jane());

        Assert.Equal(OnePasswordIneligibility.Unavailable, view.Reason);
    }

    [Fact]
    public async Task an_address_op_mgmt_cannot_answer_ends_the_lookup()
    {
        _client.ByEmail[Caller] = OpMgmtResult.Unavailable(502);
        _client.ByEmail[Alias] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(email: Alias));

        var view = await _service.GetOwn(Jane());

        Assert.Equal(OnePasswordIneligibility.Unavailable, view.Reason);
        Assert.Single(_client.ByEmailCalls);
    }

    [Fact]
    public async Task an_address_op_mgmt_rejects_moves_on_to_the_next()
    {
        _client.ByEmail[Caller] = OpMgmtResult.Unavailable(400);
        _client.ByEmail[Alias] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(email: Alias));

        var view = await _service.GetOwn(Jane());

        Assert.True(view.Eligible);
        Assert.Equal(Alias, view.Account!.Email);
    }

    [Fact]
    public async Task protected_account_is_not_eligible()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(isProtected: true));

        var view = await _service.GetOwn(Jane());

        Assert.Equal(OnePasswordIneligibility.Protected, view.Reason);
        Assert.NotNull(view.Account);
    }

    [Theory]
    [InlineData(OnePasswordUserState.RecoveryStarted, "MEMBER")]
    [InlineData("SUSPENDED", "MEMBER")]
    [InlineData(OnePasswordUserState.Active, "GUEST")]
    public async Task only_active_members_are_eligible(string state, string type)
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(state, type: type));

        var view = await _service.GetOwn(Jane());

        Assert.Equal(OnePasswordIneligibility.State, view.Reason);
    }

    [Fact]
    public async Task a_recent_cap_refusal_does_not_make_the_account_ineligible()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        await Seed(
            OnePasswordRecoveryStatus.Failed,
            TimeSpan.FromMinutes(30),
            OnePasswordRecoveryApplicationService.CapError
        );

        Assert.True((await _service.GetOwn(Jane())).Eligible);
    }

    [Fact]
    public async Task completion_is_degraded_while_the_completer_is_unhealthy()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Status = new OpMgmtStatusDto { CompleterHealthy = false };

        var view = await _service.GetOwn(Jane());

        Assert.True(view.CompletionDegraded);
        Assert.True(view.Eligible);
    }

    [Fact]
    public async Task an_unknown_completer_status_is_not_degraded()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Status = null;

        Assert.False((await _service.GetOwn(Jane())).CompletionDegraded);
    }

    [Fact]
    public async Task finish_is_offered_only_for_an_accepted_recovery_the_portal_started()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted));
        Assert.False((await _service.GetOwn(Jane())).CanFinish);

        await Seed();
        Assert.True((await _service.GetOwn(Jane())).CanFinish);

        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted));
        Assert.False((await _service.GetOwn(Jane())).CanFinish);
    }

    [Fact]
    public async Task finish_is_not_offered_for_a_request_on_another_1password_user()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(
            FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted, id: "ZZZZZZZZZZZZZZZZZZZZZZZZZZ")
        );
        await Seed();

        Assert.False((await _service.GetOwn(Jane())).CanFinish);
    }

    [Fact]
    public async Task finish_is_not_offered_before_the_begin_is_confirmed()
    {
        _client.ByEmail[Caller] = Accepted();
        await Seed(confirmed: false);

        Assert.False((await _service.GetOwn(Jane())).CanFinish);
    }

    [Fact]
    public async Task finish_is_not_offered_for_a_protected_account()
    {
        _client.ByEmail[Caller] = Accepted(isProtected: true);
        await Seed();

        var view = await _service.GetOwn(Jane());

        Assert.False(view.CanFinish);
        Assert.Equal(OnePasswordIneligibility.Protected, view.Reason);
    }

    [Fact]
    public async Task finish_is_not_offered_once_the_user_signed_in_after_the_begin()
    {
        _client.ByEmail[Caller] = Accepted(lastAuthAt: "2026-11-30T11:55:00Z");
        await Seed();

        Assert.False((await _service.GetOwn(Jane())).CanFinish);
    }

    [Fact]
    public async Task a_started_request_blocks_another_begin_while_the_user_is_active()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        await Seed(confirmed: false, age: TimeSpan.FromSeconds(30));

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(OnePasswordIneligibility.State, result.Reason);
        Assert.Empty(_client.BeginCalls);
    }

    [Fact]
    public async Task the_link_is_flagged_for_a_recovery_older_than_the_hint()
    {
        var request = await Seed(age: OnePasswordRecoveryApplicationService.LinkLifetimeHint + TimeSpan.FromMinutes(1));
        _client.ByEmail[Caller] = InRecovery(OnePasswordUserState.RecoveryStarted, request.RequestedAt);

        Assert.True((await _service.GetOwn(Jane())).LinkMayHaveExpired);
    }

    [Fact]
    public async Task the_link_is_not_flagged_for_a_recent_recovery()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted));
        await Seed(age: TimeSpan.FromDays(6));

        Assert.False((await _service.GetOwn(Jane())).LinkMayHaveExpired);
    }

    // ---- Begin ----

    [Fact]
    public async Task begin_records_a_started_request_and_begins_with_the_matched_address()
    {
        _client.ByEmail[Alias] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(email: Alias));
        _client.Begin.Enqueue(
            FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted, email: Alias), 202)
        );

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Ok, result.Outcome);
        Assert.Equal((OpId, Alias, Caller), Assert.Single(_client.BeginCalls));
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal(UserId.Parse(Caller), row.UserId);
        Assert.Equal(OpId, row.OnePasswordUserId);
        Assert.Equal(Alias, row.OnePasswordEmail);
        Assert.Equal(Now, row.RequestedAt);
        Assert.Equal(Now, row.ConfirmedAt);
        Assert.Equal(LastAuth, row.LastAuthAt);
        Assert.True(result.View.LastRequest!.Confirmed);
        Assert.Equal(OnePasswordUserState.RecoveryStarted, result.View.Account!.State);
        Assert.False(result.View.Eligible);
        Assert.Equal(row.Id, result.View.LastRequest!.Id);
    }

    [Fact]
    public async Task begin_when_not_eligible_records_nothing()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(isProtected: true));

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(OnePasswordIneligibility.Protected, result.Reason);
        Assert.Empty(_client.BeginCalls);
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task begin_by_a_service_principal_is_not_eligible()
    {
        var result = await _service.BeginRecovery(
            User(("idtyp", "app"), ("oid", "3f0f2f1e-5a4e-4f59-9a55-7d7d1f0b1c2d"))
        );

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Empty(_client.ByEmailCalls);
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task begin_refused_by_the_cap_fails_the_request_with_the_cap_error()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(FakeOpMgmtClient.Refused(429, OpMgmtRefusal.Cap, OnePasswordUserState.Active));

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(OnePasswordIneligibility.Cap, result.Reason);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal(OnePasswordRecoveryApplicationService.CapError, row.Error);
        Assert.Equal(Now, row.CompletedAt);
    }

    [Theory]
    [InlineData(409, OpMgmtRefusal.State, OnePasswordIneligibility.State)]
    [InlineData(409, OpMgmtRefusal.Type, OnePasswordIneligibility.State)]
    [InlineData(403, OpMgmtRefusal.Protected, OnePasswordIneligibility.Protected)]
    public async Task begin_refused_by_op_mgmt_fails_the_request(
        int status,
        string reason,
        OnePasswordIneligibility portalReason
    )
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(FakeOpMgmtClient.Refused(status, reason, OnePasswordUserState.Active));

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(portalReason, result.Reason);
        Assert.Equal(portalReason, result.View.Reason);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal($"op-mgmt refused: {reason}", row.Error);
    }

    [Fact]
    public async Task begin_without_an_answer_never_confirms_by_looking_up_the_account()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(OpMgmtResult.Unavailable(0));
        _client.ById.Enqueue(InRecovery(OnePasswordUserState.RecoveryStarted, Now));

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Pending, result.Outcome);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Null(row.ConfirmedAt);
        Assert.Empty(_client.ByIdCalls);
    }

    [Fact]
    public async Task begin_gateway_error_leaves_the_request_unconfirmed()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(OpMgmtResult.Unavailable(502));

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Pending, result.Outcome);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Null(row.ConfirmedAt);
        Assert.Equal("begin unconfirmed: op-mgmt unavailable (502)", row.Error);
    }

    [Fact]
    public async Task begin_without_an_answer_and_the_user_still_active_is_pending()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(OpMgmtResult.Unavailable(0));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Pending, result.Outcome);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Null(row.ConfirmedAt);
    }

    [Fact]
    public async Task begin_success_without_provider_timestamps_is_unconfirmed()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(
            FakeOpMgmtClient.Ok(new OpMgmtUserDto { Id = OpId, State = OnePasswordUserState.RecoveryStarted }, 202)
        );

        var result = await _service.BeginRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Pending, result.Outcome);
        Assert.False(result.View.Eligible);
        Assert.False(result.View.LastRequest!.Confirmed);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal(OnePasswordRecoveryApplicationService.NotThisRequestError, row.Error);
    }

    // ---- Finish ----

    [Fact]
    public async Task finish_without_a_started_request_does_nothing()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted));
        await Seed(OnePasswordRecoveryStatus.Completed);

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NoRecoveryInProgress, result.Outcome);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task finish_completes_with_the_requests_user_and_address()
    {
        var request = await Seed(email: Alias);
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));
        _client.ByEmail[Alias] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(email: Alias));

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Ok, result.Outcome);
        Assert.Equal((OpId, Alias, Caller), Assert.Single(_client.CompleteCalls));
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Portal, row.CompletedBy);
        Assert.Equal(Now, row.CompletedAt);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, result.View.LastRequest!.Status);
    }

    [Fact]
    public async Task job_leaves_an_active_account_alone_while_finish_is_saving_its_result()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        var active = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.ById.Enqueue(active);
        _client.ByEmail[Caller] = active;
        _client.CompleteHandler = async () =>
        {
            await _service.ActOnPendingRecoveries();
            Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(request.Id)).Status);
            return active;
        };

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Ok, result.Outcome);
        Assert.Single(_client.CompleteCalls);
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Portal, row.CompletedBy);
        Assert.Null(row.CompletionLeaseUntil);
    }

    [Fact]
    public async Task job_does_not_attribute_a_completion_to_an_admin_when_the_finish_answer_was_lost()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));
        _client.Complete.Enqueue(OpMgmtResult.Unavailable(0));

        Assert.Equal(OnePasswordActionOutcome.Failed, (await _service.FinishRecovery(Jane())).Outcome);
        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Closed, row.Status);
        Assert.Null(row.CompletedBy);
        Assert.Equal(OnePasswordRecoveryApplicationService.CompletionUnverifiedError, row.Error);
        Assert.Single(_client.CompleteCalls);
    }

    [Fact]
    public async Task only_the_current_completion_can_save_its_result_after_a_lease_expires()
    {
        var request = await Seed();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var expires = Now.AddMinutes(5);
        Assert.True(await _repository.TryClaimCompletionLease(request.Id, null, first, Now, expires));
        Assert.False(await _repository.TryClaimCompletionLease(request.Id, first, second, Now, expires));
        Assert.False(await _repository.TryMarkAs(request.Id, OnePasswordRecoveryStatus.Closed, expires));

        Assert.True(
            await _repository.TryClaimCompletionLease(request.Id, first, second, expires, expires.AddMinutes(5))
        );
        await _repository.ReleaseCompletionLease(request.Id, first);
        Assert.False(
            await _repository.TryMarkAsUnderLease(request.Id, first, OnePasswordRecoveryStatus.Completed, expires)
        );
        Assert.True(
            await _repository.TryMarkAsUnderLease(request.Id, second, OnePasswordRecoveryStatus.Completed, expires)
        );
    }

    [Fact]
    public async Task finish_finding_the_user_already_active_never_calls_op_mgmt_to_complete()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NoRecoveryInProgress, result.Outcome);
        Assert.Null((await Row(request.Id)).CompletedBy);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task finish_before_the_user_accepted_is_not_eligible_and_keeps_the_request()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted)));

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(OnePasswordIneligibility.State, result.Reason);
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Null(row.Error);
    }

    [Fact]
    public async Task finish_failing_keeps_the_request_started_with_the_error()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(OpMgmtResult.Unavailable(502));

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.Failed, result.Outcome);
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal("op-mgmt unavailable (502)", row.Error);
    }

    [Fact]
    public async Task finish_on_a_protected_account_fails_the_request_without_completing()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted(isProtected: true));

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(OnePasswordIneligibility.Protected, result.Reason);
        Assert.Empty(_client.CompleteCalls);
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal(OnePasswordRecoveryApplicationService.ProtectedError, row.Error);
    }

    [Fact]
    public async Task finish_refused_as_protected_by_op_mgmt_fails_the_request()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(
            FakeOpMgmtClient.Refused(403, OpMgmtRefusal.Protected, OnePasswordUserState.RecoveryAccepted)
        );

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordIneligibility.Protected, result.Reason);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task finish_cannot_act_on_an_unconfirmed_request()
    {
        await Seed(confirmed: false);
        _client.ById.Enqueue(Accepted());

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task finish_after_the_user_signed_in_has_no_recovery_to_finish()
    {
        await Seed();
        _client.ById.Enqueue(Accepted(lastAuthAt: "2026-11-30T11:55:00Z"));

        var result = await _service.FinishRecovery(Jane());

        Assert.Equal(OnePasswordActionOutcome.NoRecoveryInProgress, result.Outcome);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task finish_does_not_overwrite_a_request_the_job_completed()
    {
        var request = await Seed();
        Assert.True(
            await _repository.TryMarkAs(
                request.Id,
                OnePasswordRecoveryStatus.Completed,
                Now,
                OnePasswordRecoveryCompletedBy.Job
            )
        );

        Assert.False(
            await _repository.TryMarkAs(
                request.Id,
                OnePasswordRecoveryStatus.Completed,
                Now,
                OnePasswordRecoveryCompletedBy.Portal
            )
        );
        Assert.Equal(OnePasswordRecoveryCompletedBy.Job, (await Row(request.Id)).CompletedBy);
    }

    // ---- Completion job ----

    [Fact]
    public async Task job_completes_an_accepted_recovery()
    {
        var request = await Seed(email: Alias);
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();

        Assert.Equal((OpId, OpMgmtClient.JobActor), Assert.Single(_client.ByIdCalls));
        Assert.Equal((OpId, Alias, OpMgmtClient.JobActor), Assert.Single(_client.CompleteCalls));
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Job, row.CompletedBy);
        Assert.Equal(Now, row.CompletedAt);
    }

    [Fact]
    public async Task job_closes_a_recovery_someone_else_just_completed()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(FakeOpMgmtClient.Refused(409, OpMgmtRefusal.State, OnePasswordUserState.Active));

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Closed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.External, row.CompletedBy);
    }

    [Fact]
    public async Task job_records_a_failed_completion_and_retries()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(OpMgmtResult.Unavailable(502));

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal("op-mgmt unavailable (502)", row.Error);
        Assert.Equal(Now.AddMinutes(5), row.NextCheckAt);
    }

    [Fact]
    public async Task job_fails_a_completion_op_mgmt_refuses_as_protected()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(
            FakeOpMgmtClient.Refused(403, OpMgmtRefusal.Protected, OnePasswordUserState.RecoveryAccepted)
        );

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal(OnePasswordRecoveryApplicationService.ProtectedError, row.Error);
    }

    [Fact]
    public async Task job_fails_an_accepted_recovery_of_a_protected_account_without_completing()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted(isProtected: true));

        await _service.ActOnPendingRecoveries();

        Assert.Empty(_client.CompleteCalls);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_fails_a_completion_op_mgmt_cannot_match()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(FakeOpMgmtClient.NotFound);

        await _service.ActOnPendingRecoveries();

        Assert.Equal(OnePasswordRecoveryStatus.Failed, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_closes_a_confirmed_recovery_that_ended_outside_the_portal()
    {
        var request = await Seed(age: TimeSpan.FromSeconds(30));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Closed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.External, row.CompletedBy);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task job_closes_a_request_whose_user_signed_in_after_the_begin()
    {
        // Signing in cancelled the portal's recovery; an admin then began another.
        var request = await Seed();
        _client.ById.Enqueue(Accepted(lastAuthAt: "2026-11-30T11:55:00Z"));

        await _service.ActOnPendingRecoveries();

        Assert.Empty(_client.CompleteCalls);
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Closed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.External, row.CompletedBy);
    }

    [Fact]
    public async Task job_leaves_an_unconfirmed_request_whose_begin_may_still_be_running()
    {
        var request = await Seed(age: TimeSpan.FromSeconds(30), confirmed: false);
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();

        Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_fails_an_unconfirmed_request_whose_begin_never_took_effect()
    {
        var request = await Seed(age: OnePasswordRecoveryApplicationService.BeginWindow, confirmed: false);
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal("begin unconfirmed, 1Password state ACTIVE", row.Error);
    }

    [Fact]
    public async Task job_does_not_confirm_a_recovery_even_with_a_matching_start_time()
    {
        var request = await Seed(age: TimeSpan.FromMinutes(10), confirmed: false);
        _client.ById.Enqueue(
            InRecovery(OnePasswordUserState.RecoveryStarted, request.RequestedAt + TimeSpan.FromMinutes(2))
        );

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Null(row.ConfirmedAt);
    }

    [Fact]
    public async Task job_does_not_complete_an_admin_recovery_accepted_after_an_unanswered_begin()
    {
        var request = await Seed(age: TimeSpan.FromMinutes(30), confirmed: false);
        _client.ById.Enqueue(Accepted());

        await _service.ActOnPendingRecoveries();

        Assert.Equal(OnePasswordRecoveryStatus.Failed, (await Row(request.Id)).Status);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task job_fails_an_unconfirmed_request_whose_recovery_began_later()
    {
        // The API stopped before calling op-mgmt; an admin began a recovery after the window.
        var request = await Seed(age: TimeSpan.FromMinutes(30), confirmed: false);
        _client.ById.Enqueue(
            InRecovery(OnePasswordUserState.RecoveryStarted, request.RequestedAt + TimeSpan.FromMinutes(20))
        );

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal(OnePasswordRecoveryApplicationService.NotThisRequestError, row.Error);
    }

    [Fact]
    public async Task job_fails_an_unconfirmed_request_whose_recovery_is_older_than_it()
    {
        var request = await Seed(age: TimeSpan.FromMinutes(30), confirmed: false);
        _client.ById.Enqueue(
            InRecovery(OnePasswordUserState.RecoveryAccepted, request.RequestedAt - TimeSpan.FromMinutes(5))
        );

        await _service.ActOnPendingRecoveries();

        Assert.Empty(_client.CompleteCalls);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_keeps_a_recovery_the_user_has_not_accepted_however_old()
    {
        var request = await Seed(age: TimeSpan.FromDays(30));
        _client.ById.Enqueue(InRecovery(OnePasswordUserState.RecoveryStarted, request.RequestedAt));

        await _service.ActOnPendingRecoveries();
        await _service.ActOnPendingRecoveries();

        Assert.Single(_client.ByIdCalls);
        Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(request.Id)).Status);
        Assert.Equal(Now.AddHours(1), (await Row(request.Id)).NextCheckAt);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task job_fails_a_recovery_in_any_other_state()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User("SUSPENDED")));

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal("1Password state SUSPENDED", row.Error);
    }

    [Fact]
    public async Task job_fails_a_recovery_whose_user_is_gone()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.NotFound);

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal("1Password user not found", row.Error);
    }

    [Fact]
    public async Task job_retries_when_op_mgmt_is_unavailable()
    {
        var request = await Seed(age: TimeSpan.FromDays(30));
        _client.ById.Enqueue(OpMgmtResult.Unavailable(0));

        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal("op-mgmt lookup failed (0)", row.Error);
        Assert.Equal(Now.AddMinutes(5), row.NextCheckAt);
    }

    [Fact]
    public async Task job_ends_the_pass_at_the_first_lookup_op_mgmt_does_not_answer()
    {
        await Seed(age: TimeSpan.FromMinutes(20));
        await Seed(age: TimeSpan.FromMinutes(10));
        _client.ById.Enqueue(OpMgmtResult.Unavailable(0));

        await _service.ActOnPendingRecoveries();

        Assert.Single(_client.ByIdCalls);
    }

    [Fact]
    public async Task job_checks_other_accounts_after_a_generic_502_and_defers_the_failure()
    {
        var first = await Seed(age: TimeSpan.FromMinutes(20));
        var second = await Seed(age: TimeSpan.FromMinutes(10));
        _client.ById.Enqueue(OpMgmtResult.Unavailable(502));
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();
        await _service.ActOnPendingRecoveries();

        Assert.Equal(2, _client.ByIdCalls.Count);
        Assert.Equal(Now.AddMinutes(5), (await Row(first.Id)).NextCheckAt);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, (await Row(second.Id)).Status);
    }

    [Fact]
    public async Task job_closes_a_recovery_that_changes_before_the_completion()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(
            FakeOpMgmtClient.Refused(409, OpMgmtRefusal.Changed, OnePasswordUserState.RecoveryAccepted)
        );

        await _service.ActOnPendingRecoveries();

        Assert.Equal(OnePasswordRecoveryStatus.Closed, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_never_retries_with_a_different_acceptance_timestamp()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.ById.Enqueue(InRecovery(OnePasswordUserState.RecoveryAccepted, Now));
        _client.Complete.Enqueue(OpMgmtResult.Unavailable(502));

        await _service.ActOnPendingRecoveries();
        await _repository.ScheduleCheck(request.Id, Now);
        await _service.ActOnPendingRecoveries();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Closed, row.Status);
        Assert.Equal(Now.AddMinutes(-1), row.AcceptedUpdatedAt);
        Assert.Single(_client.CompleteCalls);
    }

    [Fact]
    public async Task job_looks_up_every_request_before_completing_any()
    {
        await Seed(age: TimeSpan.FromMinutes(20));
        await Seed(age: TimeSpan.FromMinutes(10));
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();

        Assert.Equal(new[] { "by-id", "by-id", "complete", "complete" }, _client.Log);
    }

    [Fact]
    public async Task job_stops_completing_when_op_mgmt_does_not_answer()
    {
        await Seed(age: TimeSpan.FromMinutes(20));
        await Seed(age: TimeSpan.FromMinutes(10));
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(OpMgmtResult.Unavailable(0));

        await _service.ActOnPendingRecoveries();

        Assert.Single(_client.CompleteCalls);
    }

    [Fact]
    public async Task job_moves_on_after_one_users_completer_failure()
    {
        var first = await Seed(age: TimeSpan.FromMinutes(20));
        var second = await Seed(age: TimeSpan.FromMinutes(10));
        _client.ById.Enqueue(Accepted());
        _client.Complete.Enqueue(CompleterFailed);
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();

        var failed = await Row(first.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, failed.Status);
        Assert.Equal("op-mgmt completer failed (502)", failed.Error);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, (await Row(second.Id)).Status);
    }

    [Fact]
    public async Task job_completes_nothing_while_op_mgmt_reports_the_completer_unhealthy()
    {
        var request = await Seed();
        _client.ById.Enqueue(Accepted());
        _client.Status = new OpMgmtStatusDto { CompleterHealthy = false };

        await _service.ActOnPendingRecoveries();

        Assert.Empty(_client.CompleteCalls);
        Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_only_looks_at_started_requests()
    {
        await Seed(OnePasswordRecoveryStatus.Completed);
        await Seed(OnePasswordRecoveryStatus.Failed);
        await Seed(OnePasswordRecoveryStatus.Closed);

        await _service.ActOnPendingRecoveries();

        Assert.Empty(_client.ByIdCalls);
    }

    [Fact]
    public async Task job_carries_on_after_one_request_throws()
    {
        var first = await Seed(age: TimeSpan.FromMinutes(20));
        var second = await Seed(age: TimeSpan.FromMinutes(10));
        _client.ById.Enqueue(Accepted());
        _client.ThrowOnNextComplete = true;
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.ActOnPendingRecoveries();

        Assert.Equal(2, _client.CompleteCalls.Count);
        Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(first.Id)).Status);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, (await Row(second.Id)).Status);
    }
}
