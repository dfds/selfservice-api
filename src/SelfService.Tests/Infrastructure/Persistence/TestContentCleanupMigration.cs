using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestContentCleanupMigration
{
    private const string Migration = "20261115120000_retire-legacy-content.sql";

    private static async Task Prepare(SelfServiceDbContext db)
    {
        await LegacyContentSchema.CreateTables(db);
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE \"Member\" (\"Id\" text PRIMARY KEY, \"UserSettings\" jsonb NOT NULL)"
        );
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task cleanup_preserves_shared_content_attachments_and_consent_while_removing_only_old_tables()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await Prepare(db);
        var now = DateTime.UtcNow;
        var item = ContentItem.Create(
            ContentType.News,
            "Edited shared content",
            "Keep this body",
            now,
            "editor",
            now,
            ContentStatus.Published,
            true,
            attachments: new[]
            {
                new ContentAttachmentInput(null, "https://example.com", ContentAttachmentType.Image, "Keep attachment"),
            }
        );
        db.ContentItems.Add(item);
        await db.SaveChangesAsync();
        var id = (Guid)item.Id;
        var attachmentId = Assert.Single(item.Attachments).Id;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"NewsItem\" VALUES ({id}, 'Stale source', 'Old body', TIMESTAMP '2026-01-01', FALSE, 'old-author', TIMESTAMP '2026-01-01', NULL, NULL)"
        );
        var rows = new Dictionary<string, string>
        {
            ["in"] = "{\"signedUpForDemos\":true,\"seenReleaseNoteIds\":[\"keep-me\"],\"nested\":{\"theme\":\"dark\"}}",
            ["out"] = "{\"signedUpForDemos\":false,\"showOnlyMyCapabilities\":true}",
            ["canonical-false"] = "{\"signedUpForDemos\":true,\"signedUpForEvents\":false}",
            ["canonical-true"] = "{\"signedUpForDemos\":false,\"signedUpForEvents\":true}",
            ["canonical-only"] = "{\"signedUpForEvents\":true}",
            ["missing"] = "{\"showDeletedCapabilities\":true}",
        };
        foreach (var (memberId, json) in rows)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Member\" VALUES ({memberId}, {json}::jsonb)");

        await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(Migration));

        db.ChangeTracker.Clear();
        var retained = await db.ContentItems.Include(x => x.Attachments).SingleAsync();
        Assert.Equal(id, (Guid)retained.Id);
        Assert.Equal("Edited shared content", retained.Title);
        Assert.Equal("Keep this body", retained.Content);
        Assert.True(retained.IsHighlighted);
        Assert.Equal("editor", retained.CreatedBy);
        Assert.Equal("editor", retained.ModifiedBy);
        Assert.Equal(attachmentId, Assert.Single(retained.Attachments).Id);
        var obsoleteTables = await db
            .Database.SqlQueryRaw<string>(
                "SELECT tablename AS \"Value\" FROM pg_tables WHERE schemaname = current_schema() AND tablename IN ('NewsItem','Event','EventAttachment','ReleaseNote','ReleaseNoteHistory')"
            )
            .ToListAsync();
        Assert.Empty(obsoleteTables);
        var settings = await db
            .Database.SqlQueryRaw<string>(
                "SELECT \"UserSettings\"::text AS \"Value\" FROM \"Member\" WHERE \"Id\" = 'in'"
            )
            .SingleAsync();
        var parsed = JsonSerializer.Deserialize<JsonElement>(settings);
        Assert.True(parsed.GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(parsed.TryGetProperty("signedUpForDemos", out _));
        Assert.Equal("keep-me", parsed.GetProperty("seenReleaseNoteIds")[0].GetString());
        Assert.Equal("dark", parsed.GetProperty("nested").GetProperty("theme").GetString());
        foreach (var memberId in new[] { "out", "canonical-false", "canonical-true", "canonical-only" })
        {
            var json = await db
                .Database.SqlQuery<string>(
                    $"SELECT \"UserSettings\"::text AS \"Value\" FROM \"Member\" WHERE \"Id\" = {memberId}"
                )
                .SingleAsync();
            var value = JsonSerializer.Deserialize<JsonElement>(json);
            Assert.False(value.TryGetProperty("signedUpForDemos", out _));
            Assert.Equal(
                memberId is "canonical-true" or "canonical-only",
                value.GetProperty("signedUpForEvents").GetBoolean()
            );
        }
        var missing = await db
            .Database.SqlQueryRaw<string>(
                "SELECT \"UserSettings\"::text AS \"Value\" FROM \"Member\" WHERE \"Id\" = 'missing'"
            )
            .SingleAsync();
        Assert.False(JsonSerializer.Deserialize<JsonElement>(missing).TryGetProperty("signedUpForEvents", out _));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task unexpected_dependencies_abort_and_roll_back_earlier_drops_and_preference_changes()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await Prepare(db);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE "ExternalConsumer" ("NewsId" uuid REFERENCES "NewsItem"("Id"));
            INSERT INTO "Member" VALUES ('member', jsonb_build_object('signedUpForDemos', TRUE));
            """
        );

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(Migration))
        );

        Assert.Equal(PostgresErrorCodes.DependentObjectsStillExist, error.SqlState);
        Assert.Equal(
            5,
            await db
                .Database.SqlQueryRaw<int>(
                    "SELECT COUNT(*)::int AS \"Value\" FROM pg_tables WHERE schemaname = current_schema() AND tablename IN ('NewsItem','Event','EventAttachment','ReleaseNote','ReleaseNoteHistory')"
                )
                .SingleAsync()
        );
        var settings = await db
            .Database.SqlQueryRaw<string>(
                "SELECT \"UserSettings\"::text AS \"Value\" FROM \"Member\" WHERE \"Id\" = 'member'"
            )
            .SingleAsync();
        Assert.True(JsonSerializer.Deserialize<JsonElement>(settings).GetProperty("signedUpForDemos").GetBoolean());
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("signedUpForDemos")]
    [InlineData("signedUpForEvents")]
    public async Task malformed_consent_aborts_before_tables_or_preferences_are_changed(string key)
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await Prepare(db);
        var invalid = JsonSerializer.Serialize(new Dictionary<string, object> { [key] = "not-a-boolean" });
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO \"Member\" VALUES ('invalid', {invalid}::jsonb), ('valid', '{{\"signedUpForDemos\":true}}'::jsonb)"
        );
        await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(Migration))
        );
        Assert.Equal(
            5,
            await db
                .Database.SqlQueryRaw<int>(
                    "SELECT COUNT(*)::int AS \"Value\" FROM pg_tables WHERE schemaname = current_schema() AND tablename IN ('NewsItem','Event','EventAttachment','ReleaseNote','ReleaseNoteHistory')"
                )
                .SingleAsync()
        );
        var valid = await db
            .Database.SqlQueryRaw<string>(
                "SELECT \"UserSettings\"::text AS \"Value\" FROM \"Member\" WHERE \"Id\" = 'valid'"
            )
            .SingleAsync();
        Assert.True(JsonSerializer.Deserialize<JsonElement>(valid).GetProperty("signedUpForDemos").GetBoolean());
    }
}
