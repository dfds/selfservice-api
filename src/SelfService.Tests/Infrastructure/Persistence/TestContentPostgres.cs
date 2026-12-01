using Microsoft.EntityFrameworkCore;
using Moq;
using Npgsql;
using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestContentPostgres
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Category", "Integration")]
    public async Task postgres_schema_round_trips_utc_and_enforces_one_highlight()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var repo = new ContentRepository(db);
        await repo.LockMutations();
        var item = ContentItem.Create(
            ContentType.Event,
            "Title",
            "Body",
            Now,
            "tester",
            Now,
            ContentStatus.Published,
            true,
            attachments: new[]
            {
                new ContentAttachmentInput(null, "https://example.com", ContentAttachmentType.Document, null),
            }
        );
        await repo.Add(item);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var loaded = await repo.Find(item.Id);
        Assert.Equal(Now, loaded!.Date);
        Assert.Equal(DateTimeKind.Utc, loaded.Date.Kind);
        Assert.Equal(DateTimeKind.Utc, Assert.Single(loaded.Attachments).CreatedAt.Kind);
        var second = ContentItem.Create(
            ContentType.News,
            "Second",
            "Body",
            Now,
            "tester",
            Now,
            ContentStatus.Published,
            true
        );
        await repo.Add(second);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(
            PostgresErrorCodes.UniqueViolation,
            Assert.IsType<PostgresException>(error.InnerException).SqlState
        );
        db.Entry(second).State = EntityState.Detached;
        await repo.Remove(loaded);
        await db.SaveChangesAsync();
        Assert.Empty(await db.ContentAttachments.Where(x => x.ContentItemId == item.Id).ToListAsync());
        await transaction.RollbackAsync();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task concurrent_highlight_creates_commit_with_one_global_winner()
    {
        await using var database = await ContentPostgresDatabase.Create();
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        async Task<ContentItemId> Create(ContentType type)
        {
            await using var db = database.CreateDbContext();
            await using var transaction = await db.Database.BeginTransactionAsync();
            if (Interlocked.Increment(ref started) == 2)
                ready.SetResult(true);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var auth = new Mock<IAuthorizationService>();
            auth.Setup(x => x.CanCreateNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(true);
            auth.Setup(x => x.CanCreateEvent(It.IsAny<PortalUser>())).ReturnsAsync(true);
            var service = new ContentService(
                new ContentRepository(db),
                new ContentAuthorization(auth.Object),
                new SystemTime(() => Now)
            );
            var user = new PortalUser(UserId.Parse("tester@example.com"), Array.Empty<UserRole>());
            var item = await service.Create(
                user,
                new ContentCreation(type, "Concurrent", "Body", Now, ContentStatus.Published, true)
            );
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return item.Id;
        }

        var ids = await Task.WhenAll(Create(ContentType.News), Create(ContentType.Event));
        await using var check = database.CreateDbContext();
        try
        {
            var items = await check.ContentItems.Where(x => x.Id == ids[0] || x.Id == ids[1]).ToListAsync();
            Assert.Equal(2, items.Count);
            Assert.Single(items.Where(x => x.IsHighlighted));
            Assert.Single(await check.ContentItems.Where(x => x.IsHighlighted).ToListAsync());
            var selected = Assert.Single(items.Where(x => x.IsHighlighted));
            check.ContentItems.Remove(selected);
            await check.SaveChangesAsync();
            Assert.Empty(await check.ContentAttachments.Where(x => x.ContentItemId == selected.Id).ToListAsync());
        }
        finally
        {
            check.ContentItems.RemoveRange(
                await check.ContentItems.Where(x => x.Id == ids[0] || x.Id == ids[1]).ToListAsync()
            );
            await check.SaveChangesAsync();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task legacy_toggle_and_new_api_update_share_the_same_atomic_highlight_slot()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var seed = database.CreateDbContext();
        var news = ContentItem.Create(ContentType.News, "News", "Body", Now, "creator", Now, ContentStatus.Published);
        var evt = ContentItem.Create(ContentType.Event, "Event", "Body", Now, "creator", Now, ContentStatus.Published);
        seed.ContentItems.AddRange(news, evt);
        await seed.SaveChangesAsync();
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        async Task Select(bool legacy)
        {
            await using var db = database.CreateDbContext();
            await using var transaction = await db.Database.BeginTransactionAsync();
            if (Interlocked.Increment(ref started) == 2)
                ready.SetResult(true);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var auth = new Mock<IAuthorizationService>();
            auth.Setup(x => x.CanUpdateNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(true);
            auth.Setup(x => x.CanUpdateEvent(It.IsAny<PortalUser>())).ReturnsAsync(true);
            var service = new ContentService(
                new ContentRepository(db),
                new ContentAuthorization(auth.Object),
                new SystemTime(() => Now.AddMinutes(1))
            );
            var user = new PortalUser(UserId.Parse("editor@example.com"), Array.Empty<UserRole>());
            if (legacy)
                await service.ToggleHighlight(user, news.Id, ContentType.News);
            else
                await service.Update(user, evt.Id, new ContentUpdate { IsHighlighted = true });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        try
        {
            await Task.WhenAll(Select(true), Select(false));
            seed.ChangeTracker.Clear();
            var items = await seed.ContentItems.Where(x => x.Id == news.Id || x.Id == evt.Id).ToListAsync();
            Assert.Single(items.Where(x => x.IsHighlighted));
            Assert.All(items, x => Assert.Equal("editor@example.com", x.ModifiedBy));
            Assert.All(items, x => Assert.Equal(Now.AddMinutes(1), x.ModifiedAt));
        }
        finally
        {
            seed.ChangeTracker.Clear();
            await seed.ContentItems.Where(x => x.Id == news.Id || x.Id == evt.Id).ExecuteDeleteAsync();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task failed_transaction_rolls_back_a_highlight_clear()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        var item = ContentItem.Create(
            ContentType.News,
            "Original",
            "Body",
            Now,
            "creator",
            Now,
            ContentStatus.Published,
            true
        );
        db.ContentItems.Add(item);
        await db.SaveChangesAsync();
        try
        {
            await using (var transaction = await db.Database.BeginTransactionAsync())
            {
                var repository = new ContentRepository(db);
                await repository.LockMutations();
                await repository.ClearOtherHighlights(ContentItemId.New(), "editor", Now.AddMinutes(1));
                await Assert.ThrowsAsync<PostgresException>(
                    () =>
                        db.Database.ExecuteSqlInterpolatedAsync(
                            $"UPDATE \"ContentItem\" SET \"Status\" = 'Draft', \"IsHighlighted\" = TRUE WHERE \"Id\" = {(Guid)item.Id}"
                        )
                );
                await transaction.RollbackAsync();
            }
            db.ChangeTracker.Clear();
            var restored = await db.ContentItems.SingleAsync(x => x.Id == item.Id);
            Assert.True(restored.IsHighlighted);
            Assert.Equal("creator", restored.ModifiedBy);
            Assert.Equal(Now, restored.ModifiedAt);
        }
        finally
        {
            db.ChangeTracker.Clear();
            db.ContentItems.Remove(await db.ContentItems.SingleAsync(x => x.Id == item.Id));
            await db.SaveChangesAsync();
        }
    }
}
