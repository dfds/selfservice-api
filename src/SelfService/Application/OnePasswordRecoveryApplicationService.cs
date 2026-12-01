using System.Security.Claims;
using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Api;
using SelfService.Infrastructure.Api.Capabilities;
using SelfService.Infrastructure.OnePassword;

namespace SelfService.Application;

// Why a caller can't begin a recovery. Null means eligible.
public static class OnePasswordIneligibility
{
    public const string NotFound = "not-found";
    public const string Protected = "protected";
    public const string State = "state";
    public const string Cap = "cap";
    public const string Unavailable = "unavailable";
}

public sealed record OnePasswordAccountView(
    OpMgmtUserDto? Account,
    string? Reason,
    OnePasswordRecoveryRequest? LastRequest,
    bool CompletionDegraded,
    bool LinkMayHaveExpired = false
)
{
    public bool Eligible => Reason is null;

    // The Finish button: the user has set their new password in a recovery this request began.
    public bool CanFinish =>
        Account is { State: OnePasswordUserState.RecoveryAccepted, Protected: false }
        && LastRequest is { Status: OnePasswordRecoveryStatus.Started, Confirmed: true } request
        && request.OnePasswordUserId == Account.Id
        && !request.SignedInSinceConfirmed(Account.LastAuthAtUtc);
}

public enum OnePasswordActionOutcome
{
    Ok,

    // Begin only: op-mgmt's answer was lost and 1Password's state doesn't settle whether the begin went
    // through. The request stays Started and unconfirmed for the job to settle.
    Pending,

    // Reason says why; nothing was changed in 1Password.
    NotEligible,

    // Finish without a Started request the portal can complete.
    NoRecoveryInProgress,

    // op-mgmt could not be reached or failed.
    Failed,
}

public sealed record OnePasswordActionResult(
    OnePasswordActionOutcome Outcome,
    OnePasswordAccountView View,
    string? Reason = null
);

public interface IOnePasswordRecoveryApplicationService
{
    Task<OnePasswordAccountView> GetOwn(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
    Task<OnePasswordActionResult> Begin(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
    Task<OnePasswordActionResult> Finish(ClaimsPrincipal principal, CancellationToken cancellationToken = default);

    // One pass of the completion job over every Started request.
    Task CompletePending(CancellationToken cancellationToken = default);
}

public class OnePasswordRecoveryApplicationService : IOnePasswordRecoveryApplicationService
{
    // Phase 0 did not find the recovery link's lifetime. After this long the portal suggests asking for a
    // new link; the request stays Started while 1Password shows the recovery.
    public static readonly TimeSpan LinkLifetimeHint = TimeSpan.FromDays(7);

    // How long after a request op-mgmt can still be running its begin: the API waits ActionTimeout, and
    // op-mgmt bounds the flow below that.
    public static readonly TimeSpan BeginWindow = OpMgmtClient.ActionTimeout + TimeSpan.FromMinutes(1);

    // Allowed difference between this host's clock and 1Password's updated_at.
    public static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(1);

    public static readonly TimeSpan CapWindow = TimeSpan.FromHours(1);
    public const string CapError = "op-mgmt refused: cap";
    public const string ProtectedError = "op-mgmt refused: protected";
    public const string NotThisRequestError = "1Password shows a recovery this request did not begin";

    private readonly IOpMgmtClient _client;
    private readonly OpMgmtStatusCache _statusCache;
    private readonly IOnePasswordRecoveryRequestRepository _repository;
    private readonly SystemTime _systemTime;
    private readonly ILogger<OnePasswordRecoveryApplicationService> _logger;

    public OnePasswordRecoveryApplicationService(
        IOpMgmtClient client,
        OpMgmtStatusCache statusCache,
        IOnePasswordRecoveryRequestRepository repository,
        SystemTime systemTime,
        ILogger<OnePasswordRecoveryApplicationService> logger
    )
    {
        _client = client;
        _statusCache = statusCache;
        _repository = repository;
        _systemTime = systemTime;
        _logger = logger;
    }

    public async Task<OnePasswordAccountView> GetOwn(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken = default
    )
    {
        if (!TryGetCaller(principal, out var userId))
        {
            return new OnePasswordAccountView(null, OnePasswordIneligibility.NotFound, null, false);
        }

        var (account, _, reason) = await Resolve(principal, userId, cancellationToken);
        return await View(userId, account, reason, cancellationToken);
    }

    public async Task<OnePasswordActionResult> Begin(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken = default
    )
    {
        if (!TryGetCaller(principal, out var userId))
        {
            var none = new OnePasswordAccountView(null, OnePasswordIneligibility.NotFound, null, false);
            return new OnePasswordActionResult(OnePasswordActionOutcome.NotEligible, none, none.Reason);
        }

        var (account, email, reason) = await Resolve(principal, userId, cancellationToken);
        var view = await View(userId, account, reason, cancellationToken);
        if (!view.Eligible)
        {
            return new OnePasswordActionResult(OnePasswordActionOutcome.NotEligible, view, view.Reason);
        }

        var request = new OnePasswordRecoveryRequest(
            id: Guid.NewGuid(),
            userId: userId,
            onePasswordUserId: account!.Id,
            onePasswordEmail: email!,
            requestedAt: _systemTime.Now
        );
        await _repository.Add(request);

        // Not cancelled with the HTTP request: op-mgmt runs begin to the end anyway, and the row must
        // record what happened.
        var actor = userId.ToString();
        var result = await _client.BeginRecovery(account.Id, email!, actor, CancellationToken.None);
        if (result.Outcome == OpMgmtOutcome.Ok)
        {
            // Without op-mgmt's post-begin read, the lookup just before begin is the baseline.
            await _repository.Confirm(request.Id, _systemTime.Now, result.User!.LastAuthAtUtc ?? account.LastAuthAtUtc);
            LogTransition(request, "began");
            return Done(OnePasswordActionOutcome.Ok, await Begun(userId, view, result.User));
        }

        if (result.Outcome == OpMgmtOutcome.Unavailable)
        {
            return await BeginUnanswered(request, userId, view, actor, result.StatusCode, cancellationToken);
        }

        var refusal = PortalReason(result.Reason);
        await _repository.Finish(
            request.Id,
            OnePasswordRecoveryStatus.Failed,
            _systemTime.Now,
            error: refusal == OnePasswordIneligibility.Cap ? CapError : $"op-mgmt refused: {result.Reason}"
        );
        LogTransition(request, $"refused by op-mgmt: {result.Reason}");
        var refused = await Reload(userId, view, cancellationToken);
        return new OnePasswordActionResult(
            OnePasswordActionOutcome.NotEligible,
            refused with
            {
                Reason = refusal,
            },
            refusal
        );
    }

    // op-mgmt may have begun the recovery and failed afterwards, or its answer was lost. One lookup
    // settles the common cases; otherwise the row stays unconfirmed and the job settles it.
    private async Task<OnePasswordActionResult> BeginUnanswered(
        OnePasswordRecoveryRequest request,
        UserId userId,
        OnePasswordAccountView view,
        string actor,
        int statusCode,
        CancellationToken cancellationToken
    )
    {
        var error = $"op-mgmt unavailable ({statusCode})";
        var check = await _client.GetUser(request.OnePasswordUserId, actor, CancellationToken.None);
        if (check is { Outcome: OpMgmtOutcome.Ok, User: { } user })
        {
            if (DatesFromRequest(request, user))
            {
                await _repository.Confirm(request.Id, _systemTime.Now, user.LastAuthAtUtc);
                LogTransition(request, $"began (confirmed after an op-mgmt error, state {user.State})");
                return Done(OnePasswordActionOutcome.Ok, await Begun(userId, view, user));
            }

            // op-mgmt answered, so its begin has ended, and the user is still ACTIVE. Without an answer,
            // op-mgmt may still be running it.
            if (user.State == OnePasswordUserState.Active && statusCode != 0)
            {
                await _repository.Finish(request.Id, OnePasswordRecoveryStatus.Failed, _systemTime.Now, error: error);
                LogTransition(request, "failed: op-mgmt unavailable");
                return Done(OnePasswordActionOutcome.Failed, await Reload(userId, view, cancellationToken));
            }
        }

        await _repository.RecordError(request.Id, $"begin unconfirmed: {error}");
        LogTransition(request, $"begin unconfirmed: {error}");
        var pending = await Reload(userId, view, cancellationToken);
        return Done(OnePasswordActionOutcome.Pending, pending with { Reason = OnePasswordIneligibility.State });
    }

    public async Task<OnePasswordActionResult> Finish(
        ClaimsPrincipal principal,
        CancellationToken cancellationToken = default
    )
    {
        if (!TryGetCaller(principal, out var userId))
        {
            var none = new OnePasswordAccountView(null, OnePasswordIneligibility.NotFound, null, false);
            return new OnePasswordActionResult(OnePasswordActionOutcome.NoRecoveryInProgress, none);
        }

        var request = await _repository.FindLatest(userId);
        if (request is not { Status: OnePasswordRecoveryStatus.Started })
        {
            return new OnePasswordActionResult(
                OnePasswordActionOutcome.NoRecoveryInProgress,
                await GetOwn(principal, cancellationToken)
            );
        }

        var actor = userId.ToString();
        var lookup = await _client.GetUser(request.OnePasswordUserId, actor, cancellationToken);
        switch (lookup.Outcome)
        {
            case OpMgmtOutcome.Unavailable:
                await _repository.RecordError(request.Id, $"op-mgmt unavailable ({lookup.StatusCode})");
                return await Finished(OnePasswordActionOutcome.Failed, principal);
            case OpMgmtOutcome.NotFound:
            case OpMgmtOutcome.Refused:
                return await Finished(OnePasswordActionOutcome.NoRecoveryInProgress, principal);
        }

        var user = lookup.User!;
        if (!request.Confirmed)
        {
            // The job confirms or fails it within a tick.
            return await Finished(OnePasswordActionOutcome.NotEligible, principal, OnePasswordIneligibility.State);
        }
        if (request.SignedInSinceConfirmed(user.LastAuthAtUtc))
        {
            return await Finished(OnePasswordActionOutcome.NoRecoveryInProgress, principal);
        }
        if (user.Protected)
        {
            await FailProtected(request, "Finish button");
            return await Finished(OnePasswordActionOutcome.NotEligible, principal, OnePasswordIneligibility.Protected);
        }

        // Not cancelled with the HTTP request: a completion op-mgmt finishes must still be recorded. A
        // user already ACTIVE gets op-mgmt's 409, which counts as completed.
        var result = await _client.CompleteRecovery(
            request.OnePasswordUserId,
            request.OnePasswordEmail,
            actor,
            CancellationToken.None
        );

        OnePasswordActionOutcome outcome;
        string? reason = null;
        if (IsCompleted(result))
        {
            if (
                await _repository.Finish(
                    request.Id,
                    OnePasswordRecoveryStatus.Completed,
                    _systemTime.Now,
                    OnePasswordRecoveryCompletedBy.Portal
                )
            )
            {
                LogTransition(request, "completed from the portal");
            }
            outcome = OnePasswordActionOutcome.Ok;
        }
        else if (result.Outcome == OpMgmtOutcome.Unavailable)
        {
            await _repository.RecordError(request.Id, $"op-mgmt unavailable ({result.StatusCode})");
            outcome = OnePasswordActionOutcome.Failed;
        }
        else
        {
            // Usually the user hasn't set their new password yet (state RECOVERY_STARTED).
            reason = PortalReason(result.Reason);
            if (reason == OnePasswordIneligibility.Protected)
            {
                await FailProtected(request, "Finish button");
            }
            outcome = OnePasswordActionOutcome.NotEligible;
        }

        return await Finished(outcome, principal, reason);
    }

    private async Task<OnePasswordActionResult> Finished(
        OnePasswordActionOutcome outcome,
        ClaimsPrincipal principal,
        string? reason = null
    ) => new(outcome, await GetOwn(principal, CancellationToken.None), reason);

    // Lookups run first, so a slow completion doesn't hold up closing or confirming the other requests.
    // The first lookup op-mgmt doesn't answer ends the pass: the rest would wait out the same timeout.
    public async Task CompletePending(CancellationToken cancellationToken = default)
    {
        var accepted = new List<OnePasswordRecoveryRequest>();
        foreach (var request in await _repository.GetStarted())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var step = await Check(request, cancellationToken);
                if (step == JobStep.Retry)
                {
                    break;
                }
                if (step == JobStep.Complete)
                {
                    accepted.Add(request);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogJobError(ex, request);
            }
        }

        foreach (var request in accepted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!await Complete(request))
                {
                    break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogJobError(ex, request);
            }
        }
    }

    private enum JobStep
    {
        Done,
        Complete,

        // op-mgmt did not answer; the request is retried next tick.
        Retry,
    }

    private void LogJobError(Exception ex, OnePasswordRecoveryRequest request) =>
        _logger.LogError(
            ex,
            "1Password recovery {RequestId} for {UserId} ({OnePasswordUserId}): job step failed",
            request.Id,
            request.UserId,
            request.OnePasswordUserId
        );

    private async Task<JobStep> Check(OnePasswordRecoveryRequest request, CancellationToken cancellationToken)
    {
        var lookup = await _client.GetUser(request.OnePasswordUserId, OpMgmtClient.JobActor, cancellationToken);
        switch (lookup.Outcome)
        {
            case OpMgmtOutcome.Unavailable:
                _logger.LogWarning(
                    "1Password recovery {RequestId}: op-mgmt unavailable ({StatusCode}), retrying next tick",
                    request.Id,
                    lookup.StatusCode
                );
                return JobStep.Retry;
            case OpMgmtOutcome.NotFound:
            case OpMgmtOutcome.Refused:
                await FinishByJob(request, OnePasswordRecoveryStatus.Failed, error: "1Password user not found");
                return JobStep.Done;
        }

        var user = lookup.User!;
        if (!request.Confirmed)
        {
            if (user.InRecovery)
            {
                if (!DatesFromRequest(request, user))
                {
                    await FinishByJob(request, OnePasswordRecoveryStatus.Failed, error: NotThisRequestError);
                    return JobStep.Done;
                }
                if (await _repository.Confirm(request.Id, _systemTime.Now, user.LastAuthAtUtc))
                {
                    LogTransition(request, $"begin confirmed by the job, state {user.State}");
                }
                return await Accepted(user);
            }

            if (user.State == OnePasswordUserState.Active && _systemTime.Now - request.RequestedAt < BeginWindow)
            {
                return JobStep.Done;
            }
            await FinishByJob(
                request,
                OnePasswordRecoveryStatus.Failed,
                error: $"begin did not take effect, 1Password state {user.State}"
            );
            return JobStep.Done;
        }

        if (request.SignedInSinceConfirmed(user.LastAuthAtUtc))
        {
            // Signing in cancels the recovery; one in progress now was started by someone else.
            await FinishByJob(
                request,
                OnePasswordRecoveryStatus.Closed,
                completedBy: OnePasswordRecoveryCompletedBy.External,
                error: "the user signed in after the begin"
            );
            return JobStep.Done;
        }

        switch (user.State)
        {
            case OnePasswordUserState.RecoveryAccepted:
            case OnePasswordUserState.RecoveryStarted:
                return await Accepted(user);
            case OnePasswordUserState.Active:
                await FinishByJob(
                    request,
                    OnePasswordRecoveryStatus.Closed,
                    completedBy: OnePasswordRecoveryCompletedBy.External
                );
                return JobStep.Done;
            default:
                await FinishByJob(request, OnePasswordRecoveryStatus.Failed, error: $"1Password state {user.State}");
                return JobStep.Done;
        }

        async Task<JobStep> Accepted(OpMgmtUserDto u)
        {
            if (u.State != OnePasswordUserState.RecoveryAccepted)
            {
                return JobStep.Done;
            }
            if (u.Protected)
            {
                // op-mgmt would refuse, and post to Slack, on every tick.
                await FailProtected(request, "job");
                return JobStep.Done;
            }
            return JobStep.Complete;
        }
    }

    // False when op-mgmt did not answer, which ends the pass.
    private async Task<bool> Complete(OnePasswordRecoveryRequest request)
    {
        // Not cancelled on shutdown: op-mgmt completes regardless, and the row must say so.
        var result = await _client.CompleteRecovery(
            request.OnePasswordUserId,
            request.OnePasswordEmail,
            OpMgmtClient.JobActor,
            CancellationToken.None
        );

        if (result.Outcome == OpMgmtOutcome.Ok)
        {
            await FinishByJob(
                request,
                OnePasswordRecoveryStatus.Completed,
                completedBy: OnePasswordRecoveryCompletedBy.Job
            );
            return true;
        }

        if (IsCompleted(result))
        {
            // The Finish button or an admin got there first. The button marks its own row; otherwise
            // the next tick sees ACTIVE and closes it.
            _logger.LogInformation(
                "1Password recovery {RequestId} for {UserId} ({OnePasswordUserId}) was already completed",
                request.Id,
                request.UserId,
                request.OnePasswordUserId
            );
            return true;
        }

        if (result.Outcome == OpMgmtOutcome.NotFound)
        {
            await FinishByJob(
                request,
                OnePasswordRecoveryStatus.Failed,
                error: "1Password user not found or email changed"
            );
            return true;
        }

        if (result is { Outcome: OpMgmtOutcome.Refused, Reason: OpMgmtRefusal.Protected })
        {
            await FailProtected(request, "job");
            return true;
        }

        var error =
            result.Outcome == OpMgmtOutcome.Unavailable
                ? $"op-mgmt unavailable ({result.StatusCode})"
                : $"op-mgmt refused: {result.Reason}, state {result.State}";
        await _repository.RecordError(request.Id, error);
        _logger.LogWarning(
            "1Password recovery {RequestId} for {UserId} ({OnePasswordUserId}) not completed, retrying next tick: {Error}",
            request.Id,
            request.UserId,
            request.OnePasswordUserId,
            error
        );
        return result.Outcome != OpMgmtOutcome.Unavailable;
    }

    // A protected account's recovery can only be finished by an administrator, so retrying is pointless.
    private async Task FailProtected(OnePasswordRecoveryRequest request, string by)
    {
        if (
            await _repository.Finish(
                request.Id,
                OnePasswordRecoveryStatus.Failed,
                _systemTime.Now,
                error: ProtectedError
            )
        )
        {
            LogTransition(request, $"failed: account is protected ({by})");
        }
    }

    // Whether the user's current recovery can be the one this unconfirmed request asked for: it began
    // within BeginWindow of the request. An accepted recovery's updated_at is the acceptance, so only
    // its lower bound is checked.
    private bool DatesFromRequest(OnePasswordRecoveryRequest request, OpMgmtUserDto user)
    {
        if (!user.InRecovery)
        {
            return false;
        }
        if (user.UpdatedAtUtc is not { } changed)
        {
            return _systemTime.Now - request.RequestedAt < BeginWindow;
        }
        if (changed < request.RequestedAt - ClockSkew)
        {
            return false;
        }
        return user.State == OnePasswordUserState.RecoveryAccepted
            || changed <= request.RequestedAt + BeginWindow + ClockSkew;
    }

    private async Task FinishByJob(
        OnePasswordRecoveryRequest request,
        OnePasswordRecoveryStatus status,
        string? completedBy = null,
        string? error = null
    )
    {
        if (await _repository.Finish(request.Id, status, _systemTime.Now, completedBy, error))
        {
            LogTransition(request, error is null ? status.ToString() : $"{status}: {error}");
        }
    }

    private void LogTransition(OnePasswordRecoveryRequest request, string transition) =>
        _logger.LogInformation(
            "1Password recovery {RequestId} for {UserId} ({OnePasswordUserId}): {Transition}",
            request.Id,
            request.UserId,
            request.OnePasswordUserId,
            transition
        );

    // 200 from complete, or 409 because the user is already ACTIVE.
    private static bool IsCompleted(OpMgmtResult result) =>
        result.Outcome == OpMgmtOutcome.Ok
        || result
            is { Outcome: OpMgmtOutcome.Refused, Reason: OpMgmtRefusal.State, State: OnePasswordUserState.Active };

    private static string PortalReason(string? opMgmtReason) =>
        opMgmtReason switch
        {
            OpMgmtRefusal.Protected => OnePasswordIneligibility.Protected,
            OpMgmtRefusal.Cap => OnePasswordIneligibility.Cap,
            OpMgmtRefusal.NotFound => OnePasswordIneligibility.NotFound,
            _ => OnePasswordIneligibility.State,
        };

    private static bool TryGetCaller(ClaimsPrincipal principal, out UserId userId)
    {
        userId = null!;
        var caller = principal.TryGetCallerIdentity();
        if (caller is null || caller.Type == MemberType.ServicePrincipal)
        {
            return false;
        }

        userId = caller.Id;
        return true;
    }

    // Looks the caller up by each of their DFDS addresses, in claim order, until one matches.
    private async Task<(OpMgmtUserDto? Account, string? Email, string? Reason)> Resolve(
        ClaimsPrincipal principal,
        UserId userId,
        CancellationToken cancellationToken
    )
    {
        var unavailable = false;
        foreach (var address in CallerAddresses.Of(principal))
        {
            var result = await _client.GetUserByEmail(address, userId.ToString(), cancellationToken);
            switch (result.Outcome)
            {
                case OpMgmtOutcome.Ok:
                    return (result.User, address, null);
                case OpMgmtOutcome.NotFound:
                    continue;
                default:
                    unavailable = true;
                    continue;
            }
        }

        return (null, null, unavailable ? OnePasswordIneligibility.Unavailable : OnePasswordIneligibility.NotFound);
    }

    private async Task<OnePasswordAccountView> View(
        UserId userId,
        OpMgmtUserDto? account,
        string? reason,
        CancellationToken cancellationToken
    )
    {
        var lastRequest = await _repository.FindLatest(userId);
        var healthy = await _statusCache.CompleterHealthy(_client, cancellationToken);
        return new OnePasswordAccountView(
            account,
            reason ?? Eligibility(account!, lastRequest),
            lastRequest,
            healthy == false,
            LinkMayHaveExpired(account, lastRequest)
        );
    }

    private bool LinkMayHaveExpired(OpMgmtUserDto? account, OnePasswordRecoveryRequest? request) =>
        account is { State: OnePasswordUserState.RecoveryStarted }
        && request is { Status: OnePasswordRecoveryStatus.Started }
        && _systemTime.Now - request.RequestedAt > LinkLifetimeHint;

    private string? Eligibility(OpMgmtUserDto account, OnePasswordRecoveryRequest? lastRequest)
    {
        if (account.Protected)
        {
            return OnePasswordIneligibility.Protected;
        }

        // A Started request is still settling, even with the user ACTIVE.
        if (
            account.State != OnePasswordUserState.Active
            || account.Type != "MEMBER"
            || lastRequest is { Status: OnePasswordRecoveryStatus.Started }
        )
        {
            return OnePasswordIneligibility.State;
        }

        if (
            lastRequest is { Status: OnePasswordRecoveryStatus.Failed, Error: CapError }
            && _systemTime.Now - lastRequest.RequestedAt < CapWindow
        )
        {
            return OnePasswordIneligibility.Cap;
        }

        return null;
    }

    private async Task<OnePasswordAccountView> Reload(
        UserId userId,
        OnePasswordAccountView view,
        CancellationToken cancellationToken
    ) => view with { LastRequest = await _repository.FindLatest(userId) };

    // The user is no longer ACTIVE, so no further begin is offered.
    private async Task<OnePasswordAccountView> Begun(
        UserId userId,
        OnePasswordAccountView view,
        OpMgmtUserDto account
    ) =>
        view with
        {
            Account = account,
            LastRequest = await _repository.FindLatest(userId),
            Reason = OnePasswordIneligibility.State,
        };

    private static OnePasswordActionResult Done(OnePasswordActionOutcome outcome, OnePasswordAccountView view) =>
        new(outcome, view);
}
