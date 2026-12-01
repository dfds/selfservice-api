namespace SelfService.Domain.Models;

public enum OnePasswordRecoveryStatus
{
    // The portal began the recovery; the completion job and the Finish button may complete it.
    Started,
    Completed,

    // The user became ACTIVE without us: an admin completed it in the web UI, or the user cancelled
    // it by signing in with their old credentials. 1Password doesn't say which.
    Closed,
    Expired,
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
        DateTime? completedAt = null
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
}
