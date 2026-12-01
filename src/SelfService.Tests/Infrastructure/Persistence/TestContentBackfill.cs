using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Domain.Models;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestContentBackfill
{
    private static async Task Backfill(SelfService.Infrastructure.Persistence.SelfServiceDbContext db)
    {
        // Run the unmodified production scripts together to verify transactional rollback.
        await using var transaction = await db.Database.BeginTransactionAsync();
        foreach (
            var script in new[]
            {
                "20261113120000_backfill-releasenote.sql",
                "20261113130000_backfill-news.sql",
                "20261113140000_backfill-event.sql",
            }
        )
            await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(script));
        await transaction.CommitAsync();
    }

    private static readonly Guid NewsId = Guid.Parse("c1000000-0000-0000-0000-000000000001");
    private static readonly Guid EventId = Guid.Parse("c2000000-0000-0000-0000-000000000001");
    private static readonly Guid ReleaseId = Guid.Parse("c3000000-0000-0000-0000-000000000001");
    private static readonly Guid AttachmentId = Guid.Parse("c4000000-0000-0000-0000-000000000001");

    private static async Task SeedLegacy(SelfService.Infrastructure.Persistence.SelfServiceDbContext db)
    {
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "NewsItem" VALUES
              ('c1000000-0000-0000-0000-000000000001', 'News', '<p>Entire body; café</p>', TIMESTAMP '2026-06-15 23:59:59', TRUE,
               'news-author', TIMESTAMP '2026-03-29 01:30:00', NULL, NULL),
              ('c1000000-0000-0000-0000-000000000002', 'Edited news', 'Body', TIMESTAMP '2025-01-01', FALSE,
               'news-author', TIMESTAMP '2025-01-01', TIMESTAMP '2026-10-25 01:30:00', 'Authored summary');
            INSERT INTO "Event" VALUES
              ('c2000000-0000-0000-0000-000000000001', TIMESTAMP '2026-06-15 14:30:00', 'Demo', 'Demo body', 'Demo',
               'event-author', TIMESTAMP '2026-06-01 10:00:00');
            INSERT INTO "EventAttachment" VALUES
              ('c4000000-0000-0000-0000-000000000001', 'c2000000-0000-0000-0000-000000000001', 'https://example.com/recording?x=1&y=2',
               'Recording', NULL, TIMESTAMP '2026-06-01 10:10:00');
            INSERT INTO "ReleaseNote" VALUES
              ('c3000000-0000-0000-0000-000000000001', TIMESTAMP '2026-06-15', 'Release', 'Release body', TIMESTAMP '2026-06-01',
               'release-author', TIMESTAMP '2026-06-02 12:00:00', 'release-editor', TRUE, 12),
              ('c3000000-0000-0000-0000-000000000002', TIMESTAMP '2026-06-20', 'Draft', 'Draft body', TIMESTAMP '2026-06-01',
               'release-author', TIMESTAMP '2026-06-01', 'release-author', FALSE, 1);
            INSERT INTO "ReleaseNoteHistory" VALUES
              ('c5000000-0000-0000-0000-000000000001', 'c3000000-0000-0000-0000-000000000001', TIMESTAMP '2026-06-15',
               'Old revision', 'Old body', TIMESTAMP '2026-06-01', 'release-author', TIMESTAMP '2026-06-01', 'release-author', TRUE, 11);
            """
        );
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("UTC")]
    [InlineData("Pacific/Auckland")]
    [InlineData("America/New_York")]
    public async Task backfill_preserves_ids_values_utc_instants_audit_fallbacks_and_legacy_rows(string timezone)
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await LegacyContentSchema.CreateTables(db);
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await SeedLegacy(db);
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('TimeZone', {timezone}, false)");
        await Backfill(db);
        var rows = await db.ContentItems.Include(x => x.Attachments).ToListAsync();
        Assert.Equal(5, rows.Count);
        var news = rows.Single(x => (Guid)x.Id == NewsId);
        Assert.Equal(ContentType.News, news.Type);
        Assert.Equal(ContentStatus.Published, news.Status);
        Assert.True(news.IsHighlighted);
        Assert.Null(news.FrontpageSummary);
        Assert.Equal("<p>Entire body; café</p>", news.Content);
        Assert.Equal(news.Content, news.EffectiveFrontpageSummary);
        Assert.Equal(new DateTime(2026, 6, 15, 23, 59, 59, DateTimeKind.Utc), news.Date);
        Assert.Equal(new DateTime(2026, 3, 29, 1, 30, 0, DateTimeKind.Utc), news.CreatedAt);
        Assert.Equal(news.CreatedAt, news.ModifiedAt);
        Assert.Equal(news.CreatedBy, news.ModifiedBy);
        var edited = rows.Single(x => x.Title == "Edited news");
        Assert.Equal(new DateTime(2026, 10, 25, 1, 30, 0, DateTimeKind.Utc), edited.ModifiedAt);
        Assert.Equal("news-author", edited.ModifiedBy);
        Assert.Equal("Authored summary", edited.FrontpageSummary);
        var evt = rows.Single(x => (Guid)x.Id == EventId);
        Assert.Equal(ContentType.Event, evt.Type);
        Assert.Equal(evt.CreatedBy, evt.ModifiedBy);
        var attachment = Assert.Single(evt.Attachments);
        Assert.Equal(AttachmentId, attachment.Id);
        Assert.Equal(evt.Id, attachment.ContentItemId);
        Assert.Null(attachment.Description);
        Assert.Equal("https://example.com/recording?x=1&y=2", attachment.Url);
        Assert.Equal(new DateTime(2026, 6, 1, 10, 10, 0, DateTimeKind.Utc), attachment.CreatedAt);
        var release = rows.Single(x => (Guid)x.Id == ReleaseId);
        Assert.Equal("release-editor", release.ModifiedBy);
        Assert.Equal(new DateTime(2026, 6, 2, 12, 0, 0, DateTimeKind.Utc), release.ModifiedAt);
        Assert.Equal(ContentStatus.Draft, rows.Single(x => x.Title == "Draft").Status);
        // Seen-release-note references remain valid without rewriting member settings.
        var seenIds = JsonSerializer.Deserialize<string[]>($"[\"{ReleaseId}\"]")!;
        Assert.Contains(rows, x => x.Id.ToString() == seenIds[0]);
        Assert.Equal(
            2,
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"NewsItem\"").SingleAsync()
        );
        Assert.Equal(
            1,
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"Event\"").SingleAsync()
        );
        Assert.Equal(
            2,
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"ReleaseNote\"").SingleAsync()
        );
        Assert.Equal(
            1,
            await db
                .Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"ReleaseNoteHistory\"")
                .SingleAsync()
        );
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task late_attachment_failure_rolls_back_content_and_can_be_retried_after_the_source_is_fixed()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await LegacyContentSchema.CreateTables(db);
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await SeedLegacy(db);
        await db.Database.ExecuteSqlRawAsync("UPDATE \"EventAttachment\" SET \"AttachmentType\" = 'InvalidType'");
        var error = await Assert.ThrowsAsync<PostgresException>(() => Backfill(db));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Empty(await db.ContentItems.ToListAsync());
        Assert.Empty(await db.ContentAttachments.ToListAsync());
        Assert.Equal(
            1,
            await db
                .Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"ReleaseNoteHistory\"")
                .SingleAsync()
        );
        await db.Database.ExecuteSqlRawAsync("UPDATE \"EventAttachment\" SET \"AttachmentType\" = 'Recording'");
        await Backfill(db);
        Assert.Equal(5, await db.ContentItems.CountAsync());
        Assert.Single(await db.ContentAttachments.ToListAsync());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task modifier_fallbacks_are_independent_and_preserve_recorded_timestamps()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await LegacyContentSchema.CreateTables(db);
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await SeedLegacy(db);
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "ReleaseNote" ALTER COLUMN "ModifiedAt" DROP NOT NULL, ALTER COLUMN "ModifiedBy" DROP NOT NULL;
            UPDATE "ReleaseNote" SET "ModifiedAt" = NULL, "ModifiedBy" = '  ' WHERE "Title" = 'Release';
            UPDATE "ReleaseNote" SET "ModifiedAt" = TIMESTAMP '2026-07-01', "ModifiedBy" = NULL WHERE "Title" = 'Draft';
            """
        );
        await Backfill(db);
        var items = await db.ContentItems.Where(x => x.Type == ContentType.ReleaseNote).ToListAsync();
        var release = items.Single(x => x.Title == "Release");
        Assert.Equal(release.CreatedAt, release.ModifiedAt);
        Assert.Equal(release.CreatedBy, release.ModifiedBy);
        var draft = items.Single(x => x.Title == "Draft");
        Assert.Equal(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), draft.ModifiedAt);
        Assert.Equal(draft.CreatedBy, draft.ModifiedBy);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task later_cutovers_preserve_edits_to_already_migrated_content()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await LegacyContentSchema.CreateTables(db);
        await SeedLegacy(db);
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );

        await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script("20261113120000_backfill-releasenote.sql"));
        Assert.Equal(2, await db.ContentItems.CountAsync());
        var release = await db.ContentItems.SingleAsync(x => x.Id == ContentItemId.NewFrom(ReleaseId));
        release.Update(new ContentUpdate { Title = "Edited after Release Note cutover" }, "editor", DateTime.UtcNow);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script("20261113130000_backfill-news.sql"));
        Assert.Equal(4, await db.ContentItems.CountAsync());
        var news = await db.ContentItems.SingleAsync(x => x.Id == ContentItemId.NewFrom(NewsId));
        news.Update(new ContentUpdate { Content = "Edited after News cutover" }, "editor", DateTime.UtcNow);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script("20261113140000_backfill-event.sql"));
        db.ChangeTracker.Clear();
        Assert.Equal(5, await db.ContentItems.CountAsync());
        Assert.Equal(
            "Edited after Release Note cutover",
            (await db.ContentItems.SingleAsync(x => x.Id == ContentItemId.NewFrom(ReleaseId))).Title
        );
        Assert.Equal(
            "Edited after News cutover",
            (await db.ContentItems.SingleAsync(x => x.Id == ContentItemId.NewFrom(NewsId))).Content
        );
        var evt = await db
            .ContentItems.Include(x => x.Attachments)
            .SingleAsync(x => x.Id == ContentItemId.NewFrom(EventId));
        Assert.Equal(AttachmentId, Assert.Single(evt.Attachments).Id);
        Assert.Equal(
            "Release",
            await db
                .Database.SqlQueryRaw<string>(
                    "SELECT \"Title\" AS \"Value\" FROM \"ReleaseNote\" WHERE \"Title\" = 'Release'"
                )
                .SingleAsync()
        );
        Assert.Equal(
            "<p>Entire body; café</p>",
            await db
                .Database.SqlQueryRaw<string>("SELECT \"Body\" AS \"Value\" FROM \"NewsItem\" WHERE \"Title\" = 'News'")
                .SingleAsync()
        );
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("source-id", PostgresErrorCodes.UniqueViolation, "ContentItem_PK")]
    [InlineData("target-id", PostgresErrorCodes.UniqueViolation, "ContentItem_PK")]
    [InlineData("attachment-id", PostgresErrorCodes.UniqueViolation, "ContentAttachment_PK")]
    [InlineData("highlight", PostgresErrorCodes.RaiseException, null)]
    public async Task conflicts_abort_the_entire_backfill_without_changing_sources_or_existing_target_rows(
        string conflict,
        string expectedSqlState,
        string? expectedConstraint
    )
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await LegacyContentSchema.CreateTables(db);
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await SeedLegacy(db);
        var existingId = conflict == "target-id" ? NewsId : Guid.NewGuid();
        // Use a second source row so the EventAttachment FK remains intact.
        if (conflict == "source-id")
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO "Event" VALUES ('c1000000-0000-0000-0000-000000000001', TIMESTAMP '2026-06-01', 'Collision', 'Body', 'Demo', 'author', TIMESTAMP '2026-06-01');
                """
            );
        else
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "ContentItem" ("Id", "Type", "Title", "Content", "Date", "Status", "IsHighlighted", "CreatedAt", "CreatedBy", "ModifiedAt", "ModifiedBy")
                VALUES ({existingId}, 'Event', 'Existing target', 'Do not overwrite', TIMESTAMPTZ '2026-06-01T00:00:00Z', 'Published',
                    {conflict
                    == "highlight"}, TIMESTAMPTZ '2026-06-01T00:00:00Z', 'target-author', TIMESTAMPTZ '2026-06-01T00:00:00Z', 'target-author')
                """
            );
            if (conflict == "attachment-id")
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO "ContentAttachment" VALUES ({AttachmentId}, {existingId}, 'https://example.com/target', 'Image', NULL, TIMESTAMPTZ '2026-06-01T00:00:00Z')
                    """
                );
        }
        var before = await db.ContentItems.CountAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => Backfill(db));
        Assert.Equal(expectedSqlState, error.SqlState);
        if (expectedConstraint != null)
            Assert.Equal(expectedConstraint, error.ConstraintName);
        else
            Assert.Contains("Content backfill", error.MessageText);
        Assert.Equal(before, await db.ContentItems.CountAsync());
        Assert.Equal(
            2,
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"NewsItem\"").SingleAsync()
        );
        Assert.Equal(
            2,
            await db.Database.SqlQueryRaw<int>("SELECT COUNT(*)::int AS \"Value\" FROM \"ReleaseNote\"").SingleAsync()
        );
        if (before > 0)
            Assert.Equal("Do not overwrite", (await db.ContentItems.SingleAsync()).Content);
    }
}
