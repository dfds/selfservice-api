using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Domain.Models;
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
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await using var transaction = await db.Database.BeginTransactionAsync();
        var repo = new ContentRepository(db);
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
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgres.SqlState);
        Assert.Equal("UX_ContentItem_Highlighted", postgres.ConstraintName);
        db.Entry(second).State = EntityState.Detached;
        await repo.Remove(loaded);
        await db.SaveChangesAsync();
        Assert.Empty(await db.ContentAttachments.Where(x => x.ContentItemId == item.Id).ToListAsync());
        await transaction.RollbackAsync();
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task independent_writes_commit_while_another_content_transaction_is_open()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var first = database.CreateDbContext();
        await first.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await using var held = await first.Database.BeginTransactionAsync();
        await new ContentRepository(first).Add(
            ContentItem.Create(ContentType.News, "First", "Body", Now, "tester", Now)
        );
        await first.SaveChangesAsync();
        await using var second = database.CreateDbContext();
        await using var transaction = await second.Database.BeginTransactionAsync();
        await second.Database.ExecuteSqlRawAsync("SET LOCAL statement_timeout = '3s'");
        await new ContentRepository(second).Add(
            ContentItem.Create(ContentType.Event, "Second", "Body", Now, "tester", Now)
        );
        await second.SaveChangesAsync();
        await transaction.CommitAsync();
        await held.RollbackAsync();
        Assert.Equal("Second", (await second.ContentItems.SingleAsync()).Title);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task failed_transaction_rolls_back_a_highlight_clear()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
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
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await new ContentRepository(db).ClearOtherHighlights(ContentItemId.New(), "editor", Now.AddMinutes(1));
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
}
