using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Persistence;

public class OnePasswordRecoveryRequestRepository(SelfServiceDbContext dbContext)
    : IOnePasswordRecoveryRequestRepository
{
    public async Task<bool> TryAdd(OnePasswordRecoveryRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        if (dbContext.Database.IsNpgsql())
        {
            // Separate lock namespaces and a fixed order serialize both ownership checks across API replicas.
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(1, hashtext({request.UserId.ToString()}))",
                cancellationToken
            );
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(2, hashtext({request.OnePasswordUserId}))",
                cancellationToken
            );
        }

        if (
            await Started.AnyAsync(
                x => x.UserId == request.UserId || x.OnePasswordUserId == request.OnePasswordUserId,
                cancellationToken
            )
        )
        {
            return false;
        }

        dbContext.OnePasswordRecoveryRequests.Add(request);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private IQueryable<OnePasswordRecoveryRequest> Started =>
        dbContext.OnePasswordRecoveryRequests.Where(x => x.Status == OnePasswordRecoveryStatus.Started);

    public Task<OnePasswordRecoveryRequest?> FindCurrent(UserId userId) =>
        dbContext
            .OnePasswordRecoveryRequests.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.Status == OnePasswordRecoveryStatus.Started)
            .ThenByDescending(x => x.RequestedAt)
            .ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync();

    public Task<List<OnePasswordRecoveryRequest>> GetDue(
        DateTime now,
        int limit,
        CancellationToken cancellationToken
    ) =>
        Started
            .AsNoTracking()
            .Where(x => x.NextCheckAt <= now)
            .OrderBy(x => x.NextCheckAt)
            .ThenBy(x => x.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<bool> ClaimCheck(
        Guid id,
        DateTime now,
        DateTime nextCheckAt,
        CancellationToken cancellationToken
    ) =>
        await Started
            .Where(x => x.Id == id && x.NextCheckAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextCheckAt, nextCheckAt), cancellationToken) == 1;

    public Task ScheduleCheck(Guid id, DateTime nextCheckAt, string? error = null) =>
        Started
            .Where(x => x.Id == id)
            .ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.NextCheckAt, nextCheckAt).SetProperty(x => x.Error, x => error ?? x.Error)
            );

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

    public async Task<bool> Confirm(Guid id, DateTime at, DateTime lastAuthAt, DateTime beginUpdatedAt)
    {
        var updated = await dbContext
            .OnePasswordRecoveryRequests.Where(x =>
                x.Id == id && x.Status == OnePasswordRecoveryStatus.Started && x.ConfirmedAt == null
            )
            .ExecuteUpdateAsync(s =>
                s.SetProperty(x => x.ConfirmedAt, at)
                    .SetProperty(x => x.LastAuthAt, lastAuthAt)
                    .SetProperty(x => x.BeginUpdatedAt, beginUpdatedAt)
            );
        return updated == 1;
    }

    public Task RecordError(Guid id, string error) =>
        dbContext
            .OnePasswordRecoveryRequests.Where(x => x.Id == id && x.Status == OnePasswordRecoveryStatus.Started)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Error, error));

    public async Task<bool> ObserveAcceptance(Guid id, DateTime updatedAt) =>
        await Started
            .Where(x => x.Id == id && (x.AcceptedUpdatedAt == null || x.AcceptedUpdatedAt == updatedAt))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.AcceptedUpdatedAt, updatedAt)) == 1;
}
