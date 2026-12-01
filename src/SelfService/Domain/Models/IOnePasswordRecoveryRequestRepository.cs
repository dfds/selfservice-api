namespace SelfService.Domain.Models;

public interface IOnePasswordRecoveryRequestRepository
{
    Task Add(OnePasswordRecoveryRequest request);

    // The caller's most recent request, or null.
    Task<OnePasswordRecoveryRequest?> FindLatest(UserId userId);

    // Every Started request, oldest first.
    Task<List<OnePasswordRecoveryRequest>> GetStarted();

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

    // Sets ConfirmedAt and LastAuthAt on a Started, unconfirmed request. False when it is neither.
    Task<bool> Confirm(Guid id, DateTime at, DateTime? lastAuthAt);

    // Records an error on a request that stays Started.
    Task RecordError(Guid id, string error);
}
