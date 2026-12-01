using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestNewsCutover
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task migrates_only_news_and_retains_the_legacy_source()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script("20260422100000_create-news-table.sql"));
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20260805100000_add-frontpage-summary-to-news-item.sql")
        );
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "NewsItem" VALUES
            ('c1000000-0000-0000-0000-000000000001', 'News', 'Full body', TIMESTAMP '2026-06-15', TRUE,
             'creator', TIMESTAMP '2026-06-01', NULL, NULL);
            """
        );
        await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script("20261113130000_backfill-news.sql"));
        var item = await db.ContentItems.SingleAsync();
        Assert.Equal(ContentType.News, item.Type);
        Assert.Equal(ContentStatus.Published, item.Status);
        Assert.True(item.IsHighlighted);
        Assert.Equal("Full body", item.EffectiveFrontpageSummary);
        Assert.Equal(item.CreatedAt, item.ModifiedAt);
        Assert.Equal(
            1,
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"NewsItem\"").SingleAsync()
        );
    }
}
