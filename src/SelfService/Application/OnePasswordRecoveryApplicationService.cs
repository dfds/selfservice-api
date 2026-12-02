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

    public bool TracksCurrentRecovery =>
        Account is { Protected: false } account
        && LastRequest is { Status: OnePasswordRecoveryStatus.Started } request
        && OnePasswordRecoveryApplicationService.MatchesRecovery(request, account);

    public bool CanFinish => Account is { State: OnePasswordUserState.RecoveryAccepted } && TracksCurrentRecovery;
}

public enum OnePasswordActionOutcome
{
    Ok,

    // Begin was not confirmed. The job can retire the row after the action deadline.
    Pending,

    // Reason says why; nothing was changed in 1Password.
    NotEligible,

    // Finish without a Started request the portal can complete.
    NoRecoveryInProgress,
    Busy,

    // op-mgmt could not be reached or failed.
    Failed,
}

public sealed record OnePasswordActionResult(
    OnePasswordActionOutcome Outcome,
    OnePasswordAccountView View,
    string? Reason = null,
    int? RetryAfterSeconds = null
);

public interface IOnePasswordRecoveryApplicationService
{
    Task<OnePasswordAccountView> GetOwn(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
    Task<OnePasswordActionResult> Begin(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
    Task<OnePasswordActionResult> Finish(ClaimsPrincipal principal, CancellationToken cancellationToken = default);

    // Checks a bounded batch of due requests.
    Task CompletePending(CancellationToken cancellationToken = default);
}

public class OnePasswordRecoveryApplicationService : IOnePasswordRecoveryApplicationService
{
    public static readonly TimeSpan LinkLifetimeHint = TimeSpan.FromDays(7);

    // How long after a request op-mgmt can still be running its begin: the API waits ActionTimeout, and
    // op-mgmt bounds the flow below that.
    public static readonly TimeSpan BeginWindow =
        OpMgmtClient.ActionTimeout + OpMgmtClient.LookupTimeout + TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CompletionLease =
        OpMgmtClient.ActionTimeout + OpMgmtClient.LookupTimeout + TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan FailureDelay = TimeSpan.FromMinutes(5);
    private const int CheckBatchSize = 16;
    private const int CompletionBatchSize = 4;

    public const string CapError = "op-mgmt refused: cap";
    public const string ProtectedError = "op-mgmt refused: protected";
    public const string NotThisRequestError = "Could not verify that this is the recovery the portal started";
    public const string CompletionUnverifiedError =
        "The 1Password account changed before the portal could verify its completion";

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
        if (!await _repository.TryAdd(request, cancellationToken))
        {
            var current = await Reload(userId, view);
            return new OnePasswordActionResult(
                OnePasswordActionOutcome.NotEligible,
                current with
                {
                    Reason = OnePasswordIneligibility.State,
                },
                OnePasswordIneligibility.State
            );
        }

        var actor = userId.ToString();
        var result = await _client.BeginRecovery(account.Id, email!, actor, CancellationToken.None);
        if (result is { Outcome: OpMgmtOutcome.Ok, User: { } begun })
        {
            if (
                result.StatusCode == StatusCodes.Status202Accepted
                && begun.Id == request.OnePasswordUserId
                && begun.State == OnePasswordUserState.RecoveryStarted
                && begun.UpdatedAtUtc is { } updatedAt
                && begun.LastAuthAtUtc is { } lastAuthAt
            )
            {
                await _repository.Confirm(request.Id, _systemTime.Now, lastAuthAt, updatedAt);
                LogTransition(request, "began");
                return Done(OnePasswordActionOutcome.Ok, await Begun(userId, view, begun));
            }

            await _repository.RecordError(request.Id, NotThisRequestError);
            return Done(OnePasswordActionOutcome.Pending, await Begun(userId, view, begun));
        }

        if (result.Outcome == OpMgmtOutcome.Unavailable)
        {
            await _repository.RecordError(request.Id, $"begin unconfirmed: op-mgmt unavailable ({result.StatusCode})");
            LogTransition(request, "begin unconfirmed");
            var pending = await Reload(userId, view);
            return Done(OnePasswordActionOutcome.Pending, pending with { Reason = OnePasswordIneligibility.State });
        }

        var refusal = PortalReason(result.Reason);
        await _repository.Finish(
            request.Id,
            OnePasswordRecoveryStatus.Failed,
            _systemTime.Now,
            error: refusal == OnePasswordIneligibility.Cap ? CapError : $"op-mgmt refused: {result.Reason}"
        );
        LogTransition(request, $"refused by op-mgmt: {result.Reason}");
        var refused = await Reload(userId, view);
        return new OnePasswordActionResult(
            OnePasswordActionOutcome.NotEligible,
            refused with
            {
                Reason = refusal,
            },
            refusal,
            result.RetryAfterSeconds
        );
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

        var request = await _repository.FindCurrent(userId);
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
            return await Finished(OnePasswordActionOutcome.NotEligible, principal, OnePasswordIneligibility.State);
        }
        if (user.Protected)
        {
            await FailProtected(request, "Finish button");
            return await Finished(OnePasswordActionOutcome.NotEligible, principal, OnePasswordIneligibility.Protected);
        }
        if (!MatchesRecovery(request, user))
        {
            return await Finished(OnePasswordActionOutcome.NoRecoveryInProgress, principal);
        }
        if (user.State != OnePasswordUserState.RecoveryAccepted)
        {
            return await Finished(OnePasswordActionOutcome.NotEligible, principal, OnePasswordIneligibility.State);
        }
        if (user.UpdatedAtUtc is not { } acceptedAt || !await _repository.ObserveAcceptance(request.Id, acceptedAt))
        {
            return await Finished(OnePasswordActionOutcome.NoRecoveryInProgress, principal);
        }

        var (result, _) = await AttemptCompletion(request, user, actor, OnePasswordRecoveryCompletedBy.Portal);
        if (result is null || result.Reason == OpMgmtRefusal.Busy)
        {
            return Done(
                OnePasswordActionOutcome.Busy,
                new OnePasswordAccountView(user, OnePasswordIneligibility.State, request, false)
            );
        }

        OnePasswordActionOutcome outcome;
        string? reason = null;
        if (result.Outcome == OpMgmtOutcome.Ok)
        {
            outcome = OnePasswordActionOutcome.Ok;
        }
        else if (result.Outcome == OpMgmtOutcome.Unavailable)
        {
            await _repository.RecordError(
                request.Id,
                result.CompleterFailed
                    ? $"op-mgmt completer failed ({result.StatusCode})"
                    : $"op-mgmt unavailable ({result.StatusCode})"
            );
            outcome = OnePasswordActionOutcome.Failed;
        }
        else if (RecoveryEnded(result))
        {
            outcome = OnePasswordActionOutcome.NoRecoveryInProgress;
        }
        else
        {
            // Usually the user hasn't set their new password yet (state RECOVERY_STARTED).
            reason = PortalReason(result.Reason);
            outcome = OnePasswordActionOutcome.NotEligible;
        }

        return await Finished(outcome, principal, reason);
    }

    private async Task<OnePasswordActionResult> Finished(
        OnePasswordActionOutcome outcome,
        ClaimsPrincipal principal,
        string? reason = null
    ) => new(outcome, await GetOwn(principal, CancellationToken.None), reason);

    public async Task CompletePending(CancellationToken cancellationToken = default)
    {
        var accepted = new List<(OnePasswordRecoveryRequest Request, OpMgmtUserDto User)>();
        var now = _systemTime.Now;
        using var lookupBudget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lookupBudget.CancelAfter(OpMgmtClient.LookupTimeout);
        foreach (var request in await _repository.GetDue(now, CheckBatchSize, cancellationToken))
        {
            try
            {
                if (!await _repository.ClaimCheck(request.Id, now, now + CheckInterval, lookupBudget.Token))
                {
                    continue;
                }
                var lookup = await _client.GetUser(
                    request.OnePasswordUserId,
                    OpMgmtClient.JobActor,
                    lookupBudget.Token
                );
                if (lookup.Outcome == OpMgmtOutcome.Unavailable)
                {
                    await RetryLater(request, $"op-mgmt lookup failed ({lookup.StatusCode})");
                    if (IsServiceUnavailable(lookup))
                    {
                        break;
                    }
                    continue;
                }
                if (await Check(request, lookup) is { } user)
                {
                    accepted.Add((request, user));
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogJobError(ex, request);
            }
        }

        if (accepted.Count == 0 || await _statusCache.CompleterHealthy(_client, cancellationToken) == false)
        {
            return;
        }

        foreach (var (request, user) in accepted.Take(CompletionBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!await Complete(request, user))
                {
                    break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogJobError(ex, request);
                await RetryLater(request, "Could not finish the recovery");
            }
        }
    }

    private void LogJobError(Exception ex, OnePasswordRecoveryRequest request) =>
        _logger.LogError(
            ex,
            "1Password recovery {RequestId} for {UserId} ({OnePasswordUserId}): job step failed",
            request.Id,
            request.UserId,
            request.OnePasswordUserId
        );

    private async Task<OpMgmtUserDto?> Check(OnePasswordRecoveryRequest request, OpMgmtResult lookup)
    {
        if (lookup.Outcome is OpMgmtOutcome.NotFound or OpMgmtOutcome.Refused)
        {
            await FinishByJob(request, OnePasswordRecoveryStatus.Failed, error: "1Password user not found");
            return null;
        }

        var user = lookup.User!;
        var age = _systemTime.Now - request.RequestedAt;
        if (!request.Confirmed || request.BeginUpdatedAt is null)
        {
            // Only the Begin response can confirm ownership. The original call may still be running.
            if (age >= BeginWindow)
            {
                await FinishByJob(
                    request,
                    OnePasswordRecoveryStatus.Failed,
                    error: user.InRecovery ? NotThisRequestError : $"begin unconfirmed, 1Password state {user.State}"
                );
            }
            return null;
        }

        if (user.State == OnePasswordUserState.Active || (user.InRecovery && !MatchesRecovery(request, user)))
        {
            await CloseChanged(request);
            return null;
        }

        switch (user.State)
        {
            case OnePasswordUserState.RecoveryAccepted:
                if (user.Protected)
                {
                    await FailProtected(request, "job");
                    return null;
                }
                return user.UpdatedAtUtc is { } updatedAt && await _repository.ObserveAcceptance(request.Id, updatedAt)
                    ? user
                    : null;
            case OnePasswordUserState.RecoveryStarted:
                if (age >= TimeSpan.FromHours(1))
                {
                    var interval = age >= LinkLifetimeHint ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(15);
                    await _repository.ScheduleCheck(request.Id, _systemTime.Now + interval);
                }
                return null;
            default:
                await FinishByJob(request, OnePasswordRecoveryStatus.Failed, error: $"1Password state {user.State}");
                return null;
        }
    }

    private async Task<bool> Complete(OnePasswordRecoveryRequest request, OpMgmtUserDto user)
    {
        var (result, terminal) = await AttemptCompletion(
            request,
            user,
            OpMgmtClient.JobActor,
            OnePasswordRecoveryCompletedBy.Job
        );
        if (result is null || terminal)
        {
            return true;
        }
        if (result.Reason == OpMgmtRefusal.Busy)
        {
            return false;
        }

        var error = result switch
        {
            { CompleterFailed: true } => $"op-mgmt completer failed ({result.StatusCode})",
            { Outcome: OpMgmtOutcome.Unavailable } => $"op-mgmt unavailable ({result.StatusCode})",
            _ => $"op-mgmt refused: {result.Reason}, state {result.State}",
        };
        await RetryLater(request, error);
        return !IsServiceUnavailable(result);
    }

    private async Task<(OpMgmtResult? Result, bool Terminal)> AttemptCompletion(
        OnePasswordRecoveryRequest request,
        OpMgmtUserDto user,
        string actor,
        string completedBy
    )
    {
        var attemptId = Guid.NewGuid();
        var now = _systemTime.Now;
        if (
            !await _repository.ClaimCompletion(
                request.Id,
                request.CompletionAttemptId,
                attemptId,
                now,
                now + CompletionLease
            )
        )
        {
            return (null, false);
        }

        var releaseLease = true;
        try
        {
            // op-mgmt completes after a disconnect, so keep the lease until we record its result.
            var result = await _client.CompleteRecovery(
                request.OnePasswordUserId,
                request.OnePasswordEmail,
                actor,
                user,
                CancellationToken.None
            );
            var terminal = TerminalCompletion(result, request, completedBy);
            if (terminal.Status is { } status)
            {
                if (
                    !await _repository.FinishCompletion(
                        request.Id,
                        attemptId,
                        status,
                        _systemTime.Now,
                        terminal.CompletedBy,
                        terminal.Error
                    )
                )
                {
                    throw new InvalidOperationException(
                        $"Lost the completion lease for 1Password recovery {request.Id}"
                    );
                }
                releaseLease = false;
                LogTransition(
                    request,
                    terminal.Error is null ? $"completed by {completedBy}" : $"{status}: {terminal.Error}"
                );
            }
            return (result, terminal.Status is not null);
        }
        finally
        {
            if (releaseLease)
            {
                await _repository.ReleaseCompletion(request.Id, attemptId);
            }
        }
    }

    private static (OnePasswordRecoveryStatus? Status, string? CompletedBy, string? Error) TerminalCompletion(
        OpMgmtResult result,
        OnePasswordRecoveryRequest request,
        string completedBy
    ) =>
        result switch
        {
            { Outcome: OpMgmtOutcome.Ok } => (OnePasswordRecoveryStatus.Completed, completedBy, null),
            { Outcome: OpMgmtOutcome.Refused, Reason: OpMgmtRefusal.Protected } => (
                OnePasswordRecoveryStatus.Failed,
                null,
                ProtectedError
            ),
            { Outcome: OpMgmtOutcome.NotFound } when completedBy == OnePasswordRecoveryCompletedBy.Job => (
                OnePasswordRecoveryStatus.Failed,
                null,
                "1Password user not found or email changed"
            ),
            _ when RecoveryEnded(result) => (OnePasswordRecoveryStatus.Closed, ClosedBy(request), CloseError(request)),
            _ => (null, null, null),
        };

    private async Task RetryLater(OnePasswordRecoveryRequest request, string error)
    {
        await _repository.ScheduleCheck(request.Id, _systemTime.Now + FailureDelay, error);
        _logger.LogWarning(
            "1Password recovery {RequestId} for {UserId} ({OnePasswordUserId}) will retry: {Error}",
            request.Id,
            request.UserId,
            request.OnePasswordUserId,
            error
        );
    }

    private static bool IsServiceUnavailable(OpMgmtResult result) =>
        result.Outcome == OpMgmtOutcome.Unavailable && result.StatusCode is 0 or 401 or 403 or 503;

    private Task CloseChanged(OnePasswordRecoveryRequest request) =>
        FinishByJob(
            request,
            OnePasswordRecoveryStatus.Closed,
            completedBy: ClosedBy(request),
            error: CloseError(request)
        );

    private static string? ClosedBy(OnePasswordRecoveryRequest request) =>
        request.CompletionAttemptId is null ? OnePasswordRecoveryCompletedBy.External : null;

    private static string CloseError(OnePasswordRecoveryRequest request) =>
        request.CompletionAttemptId is null ? NotThisRequestError : CompletionUnverifiedError;

    // A protected account's recovery can only be finished by an administrator, so retrying is pointless.
    private async Task FailProtected(OnePasswordRecoveryRequest request, string by)
    {
        if (
            await _repository.Finish(
                request.Id,
                OnePasswordRecoveryStatus.Failed,
                _systemTime.Now,
                error: ProtectedError,
                observedAttemptId: request.CompletionAttemptId
            )
        )
        {
            LogTransition(request, $"failed: account is protected ({by})");
        }
    }

    internal static bool MatchesRecovery(OnePasswordRecoveryRequest request, OpMgmtUserDto user) =>
        request.Confirmed
        && request.OnePasswordUserId == user.Id
        && request.BeginUpdatedAt is { } begin
        && request.LastAuthAt is { } baseline
        && user.LastAuthAtUtc == baseline
        && user.UpdatedAtUtc is { } updated
        && (
            user.State switch
            {
                OnePasswordUserState.RecoveryStarted => updated == begin && request.AcceptedUpdatedAt is null,
                OnePasswordUserState.RecoveryAccepted => updated >= begin
                    && (request.AcceptedUpdatedAt is null || updated == request.AcceptedUpdatedAt),
                _ => false,
            }
        );

    private async Task FinishByJob(
        OnePasswordRecoveryRequest request,
        OnePasswordRecoveryStatus status,
        string? completedBy = null,
        string? error = null
    )
    {
        if (
            await _repository.Finish(
                request.Id,
                status,
                _systemTime.Now,
                completedBy,
                error,
                request.CompletionAttemptId
            )
        )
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

    private static bool RecoveryEnded(OpMgmtResult result) =>
        result is { Outcome: OpMgmtOutcome.Refused, Reason: OpMgmtRefusal.Changed }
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
                case OpMgmtOutcome.Unavailable when result.StatusCode is 0 or >= 500:
                    // op-mgmt is down or its CLI failed; the next address would wait the same timeout.
                    return (null, null, OnePasswordIneligibility.Unavailable);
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
        var lastRequest = await _repository.FindCurrent(userId);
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
        && MatchesRecovery(request, account)
        && _systemTime.Now - request.RequestedAt > LinkLifetimeHint;

    private static string? Eligibility(OpMgmtUserDto account, OnePasswordRecoveryRequest? lastRequest)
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

        return null;
    }

    private async Task<OnePasswordAccountView> Reload(UserId userId, OnePasswordAccountView view) =>
        view with
        {
            LastRequest = await _repository.FindCurrent(userId),
        };

    // The user is no longer ACTIVE, so no further begin is offered.
    private async Task<OnePasswordAccountView> Begun(
        UserId userId,
        OnePasswordAccountView view,
        OpMgmtUserDto account
    ) =>
        view with
        {
            Account = account,
            LastRequest = await _repository.FindCurrent(userId),
            Reason = OnePasswordIneligibility.State,
        };

    private static OnePasswordActionResult Done(OnePasswordActionOutcome outcome, OnePasswordAccountView view) =>
        new(outcome, view);
}
