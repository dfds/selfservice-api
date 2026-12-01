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

    private async Task<OnePasswordRecoveryRequest> Seed(
        OnePasswordRecoveryStatus status = OnePasswordRecoveryStatus.Started,
        TimeSpan? age = null,
        string? error = null,
        string email = Caller
    )
    {
        var request = new OnePasswordRecoveryRequest(
            Guid.NewGuid(),
            UserId.Parse(Caller),
            OpId,
            email,
            Now - (age ?? TimeSpan.FromMinutes(10)),
            status,
            error: error
        );
        await _repository.Add(request);
        return request;
    }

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
    public async Task a_cap_refusal_in_the_last_hour_is_reported_as_cap()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        await Seed(
            OnePasswordRecoveryStatus.Failed,
            TimeSpan.FromMinutes(30),
            OnePasswordRecoveryApplicationService.CapError
        );

        Assert.Equal(OnePasswordIneligibility.Cap, (await _service.GetOwn(Jane())).Reason);
    }

    [Fact]
    public async Task an_older_cap_refusal_is_eligible_again()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        await Seed(
            OnePasswordRecoveryStatus.Failed,
            TimeSpan.FromMinutes(61),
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

    // ---- Begin ----

    [Fact]
    public async Task begin_records_a_started_request_and_begins_with_the_matched_address()
    {
        _client.ByEmail[Alias] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(email: Alias));
        _client.Begin.Enqueue(
            FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted, email: Alias), 202)
        );

        var result = await _service.Begin(Jane());

        Assert.Equal(OnePasswordActionOutcome.Ok, result.Outcome);
        Assert.Equal((OpId, Alias, Caller), Assert.Single(_client.BeginCalls));
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal(UserId.Parse(Caller), row.UserId);
        Assert.Equal(OpId, row.OnePasswordUserId);
        Assert.Equal(Alias, row.OnePasswordEmail);
        Assert.Equal(Now, row.RequestedAt);
        Assert.Equal(OnePasswordUserState.RecoveryStarted, result.View.Account!.State);
        Assert.False(result.View.Eligible);
        Assert.Equal(row.Id, result.View.LastRequest!.Id);
    }

    [Fact]
    public async Task begin_when_not_eligible_records_nothing()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(isProtected: true));

        var result = await _service.Begin(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(OnePasswordIneligibility.Protected, result.Reason);
        Assert.Empty(_client.BeginCalls);
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task begin_by_a_service_principal_is_not_eligible()
    {
        var result = await _service.Begin(User(("idtyp", "app"), ("oid", "3f0f2f1e-5a4e-4f59-9a55-7d7d1f0b1c2d")));

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Empty(_client.ByEmailCalls);
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task begin_refused_by_the_cap_fails_the_request_with_the_cap_error()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(FakeOpMgmtClient.Refused(429, OpMgmtRefusal.Cap, OnePasswordUserState.Active));

        var result = await _service.Begin(Jane());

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
    public async Task begin_refused_by_op_mgmt_fails_the_request(int status, string reason, string portalReason)
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(FakeOpMgmtClient.Refused(status, reason, OnePasswordUserState.Active));

        var result = await _service.Begin(Jane());

        Assert.Equal(OnePasswordActionOutcome.NotEligible, result.Outcome);
        Assert.Equal(portalReason, result.Reason);
        Assert.Equal(portalReason, result.View.Reason);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal($"op-mgmt refused: {reason}", row.Error);
    }

    [Fact]
    public async Task begin_failure_after_op_mgmt_began_keeps_the_request_started()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(OpMgmtResult.Unavailable(0));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted)));

        var result = await _service.Begin(Jane());

        Assert.Equal(OnePasswordActionOutcome.Ok, result.Outcome);
        Assert.Equal(OnePasswordRecoveryStatus.Started, Assert.Single(await Rows()).Status);
    }

    [Fact]
    public async Task begin_failure_with_the_user_still_active_fails_the_request()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        _client.Begin.Enqueue(OpMgmtResult.Unavailable(502));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        var result = await _service.Begin(Jane());

        Assert.Equal(OnePasswordActionOutcome.Failed, result.Outcome);
        var row = Assert.Single(await Rows());
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal("op-mgmt unavailable (502)", row.Error);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, result.View.LastRequest!.Status);
    }

    // ---- Finish ----

    [Fact]
    public async Task finish_without_a_started_request_does_nothing()
    {
        _client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted));
        await Seed(OnePasswordRecoveryStatus.Completed);

        var result = await _service.Finish(Jane());

        Assert.Equal(OnePasswordActionOutcome.NoRecoveryInProgress, result.Outcome);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task finish_completes_with_the_requests_user_and_address()
    {
        var request = await Seed(email: Alias);
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));
        _client.ByEmail[Alias] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(email: Alias));

        var result = await _service.Finish(Jane());

        Assert.Equal(OnePasswordActionOutcome.Ok, result.Outcome);
        Assert.Equal((OpId, Alias, Caller), Assert.Single(_client.CompleteCalls));
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Portal, row.CompletedBy);
        Assert.Equal(Now, row.CompletedAt);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, result.View.LastRequest!.Status);
    }

    [Fact]
    public async Task finish_finding_the_user_already_active_counts_as_completed()
    {
        var request = await Seed();
        _client.Complete.Enqueue(FakeOpMgmtClient.Refused(409, OpMgmtRefusal.State, OnePasswordUserState.Active));

        var result = await _service.Finish(Jane());

        Assert.Equal(OnePasswordActionOutcome.Ok, result.Outcome);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Portal, (await Row(request.Id)).CompletedBy);
    }

    [Fact]
    public async Task finish_before_the_user_accepted_is_not_eligible_and_keeps_the_request()
    {
        var request = await Seed();
        _client.Complete.Enqueue(
            FakeOpMgmtClient.Refused(409, OpMgmtRefusal.State, OnePasswordUserState.RecoveryStarted)
        );

        var result = await _service.Finish(Jane());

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
        _client.Complete.Enqueue(OpMgmtResult.Unavailable(502));

        var result = await _service.Finish(Jane());

        Assert.Equal(OnePasswordActionOutcome.Failed, result.Outcome);
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal("op-mgmt unavailable (502)", row.Error);
    }

    [Fact]
    public async Task finish_does_not_overwrite_a_request_the_job_completed()
    {
        var request = await Seed();
        Assert.True(
            await _repository.Finish(
                request.Id,
                OnePasswordRecoveryStatus.Completed,
                Now,
                OnePasswordRecoveryCompletedBy.Job
            )
        );

        Assert.False(
            await _repository.Finish(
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
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.CompletePending();

        Assert.Equal((OpId, OpMgmtClient.JobActor), Assert.Single(_client.ByIdCalls));
        Assert.Equal((OpId, Alias, OpMgmtClient.JobActor), Assert.Single(_client.CompleteCalls));
        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Job, row.CompletedBy);
        Assert.Equal(Now, row.CompletedAt);
    }

    [Fact]
    public async Task job_leaves_a_recovery_someone_else_just_completed()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        _client.Complete.Enqueue(FakeOpMgmtClient.Refused(409, OpMgmtRefusal.State, OnePasswordUserState.Active));

        await _service.CompletePending();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Null(row.Error);
    }

    [Theory]
    [InlineData(OpMgmtOutcome.Unavailable, 502, null, "op-mgmt unavailable (502)")]
    [InlineData(
        OpMgmtOutcome.Refused,
        403,
        OpMgmtRefusal.Protected,
        "op-mgmt refused: protected, state RECOVERY_ACCEPTED"
    )]
    public async Task job_records_a_failed_completion_and_retries(
        OpMgmtOutcome outcome,
        int status,
        string? reason,
        string error
    )
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        _client.Complete.Enqueue(
            new OpMgmtResult(outcome, status, Reason: reason, State: OnePasswordUserState.RecoveryAccepted)
        );

        await _service.CompletePending();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Equal(error, row.Error);
    }

    [Fact]
    public async Task job_fails_a_completion_op_mgmt_cannot_match()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        _client.Complete.Enqueue(FakeOpMgmtClient.NotFound);

        await _service.CompletePending();

        Assert.Equal(OnePasswordRecoveryStatus.Failed, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_closes_a_recovery_that_ended_outside_the_portal()
    {
        var request = await Seed(age: OnePasswordRecoveryApplicationService.BeginGrace);
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.CompletePending();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Closed, row.Status);
        Assert.Equal(OnePasswordRecoveryCompletedBy.External, row.CompletedBy);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task job_leaves_an_active_user_whose_begin_may_still_be_running()
    {
        var request = await Seed(age: TimeSpan.FromSeconds(30));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.CompletePending();

        Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(request.Id)).Status);
    }

    [Fact]
    public async Task job_expires_a_recovery_the_user_never_accepted()
    {
        var expired = await Seed(age: OnePasswordRecoveryApplicationService.ExpiresAfter + TimeSpan.FromMinutes(1));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted)));

        await _service.CompletePending();

        Assert.Equal(OnePasswordRecoveryStatus.Expired, (await Row(expired.Id)).Status);
    }

    [Fact]
    public async Task job_waits_for_a_recent_recovery_the_user_has_not_accepted()
    {
        var request = await Seed(age: TimeSpan.FromDays(6));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted)));

        await _service.CompletePending();

        Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(request.Id)).Status);
        Assert.Empty(_client.CompleteCalls);
    }

    [Fact]
    public async Task job_fails_a_recovery_in_any_other_state()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User("SUSPENDED")));

        await _service.CompletePending();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal("1Password state SUSPENDED", row.Error);
    }

    [Fact]
    public async Task job_fails_a_recovery_whose_user_is_gone()
    {
        var request = await Seed();
        _client.ById.Enqueue(FakeOpMgmtClient.NotFound);

        await _service.CompletePending();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Failed, row.Status);
        Assert.Equal("1Password user not found", row.Error);
    }

    [Fact]
    public async Task job_retries_when_op_mgmt_is_unavailable()
    {
        var request = await Seed(age: TimeSpan.FromDays(30));
        _client.ById.Enqueue(OpMgmtResult.Unavailable(0));

        await _service.CompletePending();

        var row = await Row(request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Null(row.Error);
    }

    [Fact]
    public async Task job_only_looks_at_started_requests()
    {
        await Seed(OnePasswordRecoveryStatus.Completed);
        await Seed(OnePasswordRecoveryStatus.Failed);
        await Seed(OnePasswordRecoveryStatus.Closed);

        await _service.CompletePending();

        Assert.Empty(_client.ByIdCalls);
    }

    [Fact]
    public async Task job_carries_on_after_one_request_throws()
    {
        var first = await Seed(age: TimeSpan.FromMinutes(20));
        var second = await Seed(age: TimeSpan.FromMinutes(10));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        _client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        _client.ThrowOnNextComplete = true;
        _client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));

        await _service.CompletePending();

        Assert.Equal(2, _client.CompleteCalls.Count);
        Assert.Equal(OnePasswordRecoveryStatus.Started, (await Row(first.Id)).Status);
        Assert.Equal(OnePasswordRecoveryStatus.Completed, (await Row(second.Id)).Status);
    }
}
