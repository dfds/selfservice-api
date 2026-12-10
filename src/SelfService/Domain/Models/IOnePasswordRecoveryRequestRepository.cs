namespace SelfService.Domain.Models;

public interface IOnePasswordRecoveryRequestRepository
{
    Task<bool> TryAdd(OnePasswordRecoveryRequest request, CancellationToken cancellationToken);

    Task<OnePasswordRecoveryRequest?> FindCurrent(UserId userId);

    Task<List<OnePasswordRecoveryRequest>> GetDue(DateTime now, int limit, CancellationToken cancellationToken);
    Task<bool> TryClaimCheck(Guid id, DateTime now, DateTime nextCheckAt, CancellationToken cancellationToken);
    Task ScheduleCheck(Guid id, DateTime nextCheckAt, string? error = null);

    Task<bool> TryMarkAs(
        Guid id,
        OnePasswordRecoveryStatus status,
        DateTime at,
        string? completedBy = null,
        string? error = null,
        Guid? observedAttemptId = null
    );

    Task<bool> TryClaimCompletionLease(
        Guid id,
        Guid? observedAttemptId,
        Guid attemptId,
        DateTime now,
        DateTime leaseUntil
    );
    Task<bool> TryMarkAsUnderLease(
        Guid id,
        Guid attemptId,
        OnePasswordRecoveryStatus status,
        DateTime at,
        string? completedBy = null,
        string? error = null
    );
    Task ReleaseCompletionLease(Guid id, Guid attemptId);

    Task<bool> Confirm(Guid id, DateTime at, DateTime lastAuthAt, DateTime beginUpdatedAt);
    Task<bool> ObserveAcceptance(Guid id, DateTime updatedAt);

    Task RecordError(Guid id, string error);
}
