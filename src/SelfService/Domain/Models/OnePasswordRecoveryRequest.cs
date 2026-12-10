namespace SelfService.Domain.Models;

public enum OnePasswordRecoveryStatus
{
    Started,
    Completed,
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
/// One recovery the portal started for its caller. A completion lease protects the row while a call
/// to 1Password is in flight. Its attempt ID remains after release so later observations can account
/// for a completion whose result was lost.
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
        DateTime? lastAuthAt = null,
        DateTime? beginUpdatedAt = null,
        DateTime? acceptedUpdatedAt = null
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
        BeginUpdatedAt = beginUpdatedAt;
        AcceptedUpdatedAt = acceptedUpdatedAt;
        NextCheckAt = requestedAt;
    }

    public UserId UserId { get; private set; }
    public string OnePasswordUserId { get; private set; }

    public string OnePasswordEmail { get; private set; }
    public DateTime RequestedAt { get; private set; }
    public OnePasswordRecoveryStatus Status { get; private set; }
    public string? CompletedBy { get; private set; }

    public string? Error { get; private set; }
    public DateTime? CompletedAt { get; private set; }

    public DateTime? ConfirmedAt { get; private set; }

    public DateTime? LastAuthAt { get; private set; }
    public DateTime? BeginUpdatedAt { get; private set; }
    public DateTime? AcceptedUpdatedAt { get; private set; }
    public DateTime NextCheckAt { get; private set; }
    public Guid? CompletionAttemptId { get; private set; }
    public DateTime? CompletionLeaseUntil { get; private set; }

    public bool Confirmed => ConfirmedAt is not null;
}
