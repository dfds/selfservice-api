using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Persistence;

public class ContentRepository : IContentRepository
{
    private readonly SelfServiceDbContext _db;

    public ContentRepository(SelfServiceDbContext db) => _db = db;

    public Task<ContentItem?> Find(ContentItemId id) =>
        _db.ContentItems.Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == id);

    public Task<List<ContentItem>> List(
        ContentType? type,
        ContentStatus? status,
        IReadOnlyCollection<ContentType> draftTypes
    )
    {
        var allowedDraftTypes = draftTypes.ToArray();
        var query = _db
            .ContentItems.AsNoTracking()
            .Include(x => x.Attachments)
            .Where(x => x.Status == ContentStatus.Published || allowedDraftTypes.Contains(x.Type));
        if (type.HasValue)
            query = query.Where(x => x.Type == type.Value);
        if (status.HasValue)
            query = query.Where(x => x.Status == status.Value);
        return query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync();
    }

    public Task<ContentItem?> GetHighlighted() =>
        _db
            .ContentItems.AsNoTracking()
            .Include(x => x.Attachments)
            .SingleOrDefaultAsync(x => x.IsHighlighted && x.Status == ContentStatus.Published);

    public async Task Add(ContentItem item) => await _db.ContentItems.AddAsync(item);

    public Task Remove(ContentItem item)
    {
        _db.ContentItems.Remove(item);
        return Task.CompletedTask;
    }

    public async Task LockMutations()
    {
        if (_db.Database.CurrentTransaction == null)
            throw new InvalidOperationException("Content mutations require a transaction.");
        if (_db.Database.IsNpgsql())
        {
            // Serialize the global highlight's read/replace/write cycle, including when it is empty.
            // Transaction-level locks release on commit/rollback, not on connection-pool return.
            // https://www.postgresql.org/docs/current/explicit-locking.html#ADVISORY-LOCKS
            await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(193694, 1)");
        }
    }

    public async Task ClearOtherHighlights(ContentItemId exceptId, string actor, DateTime now)
    {
        // Clear in the DB before SaveChanges can set the new row, avoiding a transient unique-index violation.
        await _db
            .ContentItems.Where(x => x.IsHighlighted && x.Id != exceptId)
            .ExecuteUpdateAsync(update =>
                update
                    .SetProperty(x => x.IsHighlighted, false)
                    .SetProperty(x => x.ModifiedBy, actor)
                    .SetProperty(x => x.ModifiedAt, now)
            );
        // ExecuteUpdate bypasses tracking; keep any already-loaded entities consistent.
        // https://learn.microsoft.com/en-us/ef/core/saving/execute-insert-update-delete#change-tracking
        foreach (var entry in _db.ChangeTracker.Entries<ContentItem>())
            if (entry.Entity.Id != exceptId && entry.Entity.IsHighlighted)
                entry.Entity.ClearHighlight(actor, now);
    }
}
