namespace SelfService.Domain.Models;

public interface IOnePasswordRecoveryRequestRepository
{
    Task<bool> TryAdd(OnePasswordRecoveryRequest request, CancellationToken cancellationToken);

    Task<OnePasswordRecoveryRequest?> FindCurrent(UserId userId);

    Task<List<OnePasswordRecoveryRequest>> GetDue(DateTime now, int limit, CancellationToken cancellationToken);
    Task<bool> ClaimCheck(Guid id, DateTime now, DateTime nextCheckAt, CancellationToken cancellationToken);
    Task ScheduleCheck(Guid id, DateTime nextCheckAt, string? error = null);

    /// <summary>
    /// Moves a Started request to <paramref name="status"/>. Returns false, changing nothing, when the
    /// request is no longer Started.
    /// </summary>
    Task<bool> Finish(
        Guid id,
        OnePasswordRecoveryStatus status,
        DateTime at,
        string? completedBy = null,
        string? error = null
    );

    Task<bool> Confirm(Guid id, DateTime at, DateTime lastAuthAt, DateTime beginUpdatedAt);
    Task<bool> ObserveAcceptance(Guid id, DateTime updatedAt);

    // Records an error on a request that stays Started.
    Task RecordError(Guid id, string error);
}
