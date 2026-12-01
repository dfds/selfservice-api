namespace SelfService.Domain.Models;

public enum OnePasswordRecoveryStatus
{
    // The portal asked op-mgmt to begin the recovery. Until ConfirmedAt is set, it is not known whether
    // the begin went through.
    Started,
    Completed,

    // The recovery ended without us: an admin completed it in the web UI, or the user cancelled it by
    // signing in with their old credentials. 1Password doesn't say which.
    Closed,
    Failed,
}

public static class OnePasswordRecoveryCompletedBy
{
    public const string Job = "job";
    public const string Portal = "portal";
    public const string External = "external";
}

/// <summary>
/// One recovery the portal started for its caller. Rows are never deleted. Status leaves
/// <see cref="OnePasswordRecoveryStatus.Started"/> only through
/// <see cref="IOnePasswordRecoveryRequestRepository.Finish"/>, which is conditional on the row still
/// being Started, so the job and the Finish button can't both finish one.
/// </summary>
public class OnePasswordRecoveryRequest : Entity<Guid>
{
    public OnePasswordRecoveryRequest(
        Guid id,
        UserId userId,
        string onePasswordUserId,
        string onePasswordEmail,
        DateTime requestedAt,
        OnePasswordRecoveryStatus status = OnePasswordRecoveryStatus.Started,
        string? completedBy = null,
        string? error = null,
        DateTime? completedAt = null,
        DateTime? confirmedAt = null,
        DateTime? lastAuthAt = null
    )
        : base(id)
    {
        UserId = userId;
        OnePasswordUserId = onePasswordUserId;
        OnePasswordEmail = onePasswordEmail;
        RequestedAt = requestedAt;
        Status = status;
        CompletedBy = completedBy;
        Error = error;
        CompletedAt = completedAt;
        ConfirmedAt = confirmedAt;
        LastAuthAt = lastAuthAt;
    }

    public UserId UserId { get; private set; }
    public string OnePasswordUserId { get; private set; }

    // The caller's address that matched the 1Password user; op-mgmt requires it on complete.
    public string OnePasswordEmail { get; private set; }
    public DateTime RequestedAt { get; private set; }
    public OnePasswordRecoveryStatus Status { get; private set; }
    public string? CompletedBy { get; private set; }

    // The last failure. Set on Failed rows, and on Started rows the job will retry.
    public string? Error { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    // When the API learnt that 1Password's recovery is this request's: op-mgmt answered the begin, or a
    // lookup found a recovery dated from this request. The job and the Finish button complete only
    // confirmed requests.
    public DateTime? ConfirmedAt { get; private set; }

    // 1Password's last_auth_at at confirmation. Begin signs the user out everywhere and accepting
    // leaves it unchanged, so a later value means the user signed in, which cancels the recovery: any
    // recovery seen after that was started by someone else.
    public DateTime? LastAuthAt { get; private set; }

    public bool Confirmed => ConfirmedAt is not null;

    public bool SignedInSinceConfirmed(DateTime? lastAuthAt) => LastAuthAt is { } then && lastAuthAt > then;
}
