using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Persistence;

public class OnePasswordRecoveryRequestRepository(SelfServiceDbContext dbContext)
    : IOnePasswordRecoveryRequestRepository
{
    public async Task Add(OnePasswordRecoveryRequest request)
    {
        await dbContext.OnePasswordRecoveryRequests.AddAsync(request);
        await dbContext.SaveChangesAsync();
    }

    public Task<OnePasswordRecoveryRequest?> FindLatest(UserId userId) =>
        dbContext
            .OnePasswordRecoveryRequests.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.RequestedAt)
            .FirstOrDefaultAsync();

    public Task<List<OnePasswordRecoveryRequest>> GetStarted() =>
        dbContext
            .OnePasswordRecoveryRequests.AsNoTracking()
            .Where(x => x.Status == OnePasswordRecoveryStatus.Started)
            .OrderBy(x => x.RequestedAt)
            .ToListAsync();

    public async Task<bool> Finish(
        Guid id,
        OnePasswordRecoveryStatus status,
        DateTime at,
        string? completedBy = null,
        string? error = null
    )
    {
        var updated = await dbContext
            .OnePasswordRecoveryRequests.Where(x => x.Id == id && x.Status == OnePasswordRecoveryStatus.Started)
            .ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.Status, status)
                    .SetProperty(x => x.CompletedAt, at)
                    .SetProperty(x => x.CompletedBy, completedBy)
                    .SetProperty(x => x.Error, x => error ?? x.Error)
            );
        return updated == 1;
    }

    public async Task<bool> Confirm(Guid id, DateTime at, DateTime? lastAuthAt)
    {
        var updated = await dbContext
            .OnePasswordRecoveryRequests.Where(x =>
                x.Id == id && x.Status == OnePasswordRecoveryStatus.Started && x.ConfirmedAt == null
            )
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ConfirmedAt, at).SetProperty(x => x.LastAuthAt, lastAuthAt));
        return updated == 1;
    }

    public Task RecordError(Guid id, string error) =>
        dbContext
            .OnePasswordRecoveryRequests.Where(x => x.Id == id && x.Status == OnePasswordRecoveryStatus.Started)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Error, error));
}
