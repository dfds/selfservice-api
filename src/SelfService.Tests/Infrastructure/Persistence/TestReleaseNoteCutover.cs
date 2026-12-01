using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Domain.Models;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestReleaseNoteCutover
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task backfill_preserves_publication_audit_and_legacy_rows_and_refuses_overwrites()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await LegacyContentSchema.CreateTables(db);
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "ReleaseNote" VALUES
            ('c3000000-0000-0000-0000-000000000001', TIMESTAMP '2026-06-15', 'Release', 'Body', TIMESTAMP '2026-06-01',
             'creator', TIMESTAMP '2026-06-02', 'editor', TRUE, 12),
            ('c3000000-0000-0000-0000-000000000002', TIMESTAMP '2026-06-20', 'Draft', 'Draft body', TIMESTAMP '2026-06-01',
             'creator', TIMESTAMP '2026-06-01', 'creator', FALSE, 1);
            """
        );
        var script = ContentPostgresDatabase.Script("20261113120000_backfill-releasenote.sql");
        await db.Database.ExecuteSqlRawAsync(script);
        var items = await db.ContentItems.ToListAsync();
        Assert.Equal(2, items.Count);
        Assert.All(items, x => Assert.Equal(ContentType.ReleaseNote, x.Type));
        var published = items.Single(x => x.Title == "Release");
        Assert.Equal("c3000000-0000-0000-0000-000000000001", published.Id.ToString());
        Assert.Equal(ContentStatus.Published, published.Status);
        Assert.Equal("editor", published.ModifiedBy);
        Assert.Equal(new DateTime(2026, 6, 2, 0, 0, 0, DateTimeKind.Utc), published.ModifiedAt);
        Assert.Equal(ContentStatus.Draft, items.Single(x => x.Title == "Draft").Status);
        Assert.Equal(
            2,
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"ReleaseNote\"").SingleAsync()
        );
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(script));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal("ContentItem_PK", error.ConstraintName);
        Assert.Equal(2, await db.ContentItems.CountAsync());
    }
}
