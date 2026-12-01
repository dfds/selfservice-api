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
    bool CompletionDegraded
)
{
    public bool Eligible => Reason is null;

    // The Finish button: the user has set their new password and the portal started this recovery.
    public bool CanFinish =>
        Account is { State: OnePasswordUserState.RecoveryAccepted }
        && LastRequest is { Status: OnePasswordRecoveryStatus.Started } request
        && request.OnePasswordUserId == Account.Id;
}

public enum OnePasswordActionOutcome
{
    Ok,

    // Reason says why; nothing was changed in 1Password.
    NotEligible,

    // Finish without a Started request.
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
    // Phase 0 did not find the recovery link's lifetime; 7 days is the plan's placeholder.
    public static readonly TimeSpan ExpiresAfter = TimeSpan.FromDays(7);

    // A request is inserted before op-mgmt's begin call returns, so for a short while the user is
    // still ACTIVE. The job leaves such rows alone instead of closing them.
    public static readonly TimeSpan BeginGrace = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan CapWindow = TimeSpan.FromHours(1);
    public const string CapError = "op-mgmt refused: cap";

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
            LogTransition(request, "began");
            return Done(OnePasswordActionOutcome.Ok, Begun(view, result.User!, request));
        }

        if (result.Outcome == OpMgmtOutcome.Unavailable)
        {
            // op-mgmt may have begun the recovery and failed afterwards, or its answer was lost.
            var check = await _client.GetUser(account.Id, actor, CancellationToken.None);
            if (check is { Outcome: OpMgmtOutcome.Ok, User.State: OnePasswordUserState.RecoveryStarted })
            {
                LogTransition(request, "began (confirmed after an op-mgmt error)");
                return Done(OnePasswordActionOutcome.Ok, Begun(view, check.User!, request));
            }

            await _repository.Finish(
                request.Id,
                OnePasswordRecoveryStatus.Failed,
                _systemTime.Now,
                error: $"op-mgmt unavailable ({result.StatusCode})"
            );
            LogTransition(request, "failed: op-mgmt unavailable");
            return Done(OnePasswordActionOutcome.Failed, await Reload(userId, view, cancellationToken));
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

        // Not cancelled with the HTTP request: a completion op-mgmt finishes must still be recorded.
        var result = await _client.CompleteRecovery(
            request.OnePasswordUserId,
            request.OnePasswordEmail,
            userId.ToString(),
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
                await _repository.RecordError(request.Id, "op-mgmt refused: protected");
            }
            outcome = OnePasswordActionOutcome.NotEligible;
        }

        return new OnePasswordActionResult(outcome, await GetOwn(principal, CancellationToken.None), reason);
    }

    public async Task CompletePending(CancellationToken cancellationToken = default)
    {
        foreach (var request in await _repository.GetStarted())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await CompleteOne(request, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(
                    ex,
                    "1Password recovery {RequestId} for {UserId} ({OnePasswordUserId}): job step failed",
                    request.Id,
                    request.UserId,
                    request.OnePasswordUserId
                );
            }
        }
    }

    private async Task CompleteOne(OnePasswordRecoveryRequest request, CancellationToken cancellationToken)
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
                return;
            case OpMgmtOutcome.NotFound:
            case OpMgmtOutcome.Refused:
                await FinishByJob(request, OnePasswordRecoveryStatus.Failed, error: "1Password user not found");
                return;
        }

        var age = _systemTime.Now - request.RequestedAt;
        switch (lookup.User!.State)
        {
            case OnePasswordUserState.RecoveryAccepted:
                await Complete(request);
                return;
            case OnePasswordUserState.Active when age >= BeginGrace:
                await FinishByJob(
                    request,
                    OnePasswordRecoveryStatus.Closed,
                    completedBy: OnePasswordRecoveryCompletedBy.External
                );
                return;
            case OnePasswordUserState.Active:
                return;
            case OnePasswordUserState.RecoveryStarted when age > ExpiresAfter:
                await FinishByJob(request, OnePasswordRecoveryStatus.Expired);
                return;
            case OnePasswordUserState.RecoveryStarted:
                return;
            default:
                await FinishByJob(
                    request,
                    OnePasswordRecoveryStatus.Failed,
                    error: $"1Password state {lookup.User.State}"
                );
                return;
        }
    }

    private async Task Complete(OnePasswordRecoveryRequest request)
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
            return;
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
            return;
        }

        if (result.Outcome == OpMgmtOutcome.NotFound)
        {
            await FinishByJob(
                request,
                OnePasswordRecoveryStatus.Failed,
                error: "1Password user not found or email changed"
            );
            return;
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
            healthy == false
        );
    }

    private string? Eligibility(OpMgmtUserDto account, OnePasswordRecoveryRequest? lastRequest)
    {
        if (account.Protected)
        {
            return OnePasswordIneligibility.Protected;
        }

        if (account.State != OnePasswordUserState.Active || account.Type != "MEMBER")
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
    private static OnePasswordAccountView Begun(
        OnePasswordAccountView view,
        OpMgmtUserDto account,
        OnePasswordRecoveryRequest request
    ) => view with { Account = account, LastRequest = request, Reason = OnePasswordIneligibility.State };

    private static OnePasswordActionResult Done(OnePasswordActionOutcome outcome, OnePasswordAccountView view) =>
        new(outcome, view);
}
