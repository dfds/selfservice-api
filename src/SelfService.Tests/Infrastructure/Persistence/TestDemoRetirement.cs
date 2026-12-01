using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Domain.Models;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestDemoRetirement
{
    private const string Migration = "20261114121000_remove-demo-recordings.sql";

    private static async Task PrepareLegacy(SelfService.Infrastructure.Persistence.SelfServiceDbContext db, Guid id)
    {
        foreach (
            var script in new[]
            {
                "20251015091726_demo-recording.sql",
                "20251112085203_remove-recording-columns.sql",
                "20251113124730_demo-recordings-are-unlimited.sql",
                "20260217120000_rename_url_to_recordingUrl_in_DemoRecording.sql",
            }
        )
            await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(script));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "DemoRecording" ("Id", "RecordingDate", "Title", "Description", "RecordingUrl", "SlidesUrl", "CreatedAt", "CreatedBy")
            VALUES ({id}, TIMESTAMP '2026-06-01', 'Old demo', 'Old body', 'https://example.com/recording', NULL, TIMESTAMP '2026-06-01', 'creator')
            """
        );
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE "RbacPermissionGrants" ("Namespace" TEXT, "Permission" TEXT);
            INSERT INTO "RbacPermissionGrants" VALUES ('system-admin', 'create-demo-recording'), ('system-admin', 'create-event'), ('custom', 'create-demo-recording');
            """
        );
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task retirement_drops_only_obsolete_demo_storage_and_permissions_after_shared_event_backfill()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        var item = ContentItem.Create(
            ContentType.Event,
            "Canonical event",
            "Preserve shared content",
            DateTime.UtcNow,
            "creator",
            DateTime.UtcNow,
            ContentStatus.Published,
            attachments: new[]
            {
                new ContentAttachmentInput(
                    null,
                    "https://example.com/recording",
                    ContentAttachmentType.Recording,
                    null
                ),
            }
        );
        db.ContentItems.Add(item);
        await db.SaveChangesAsync();
        await PrepareLegacy(db, (Guid)item.Id);
        await db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(Migration));
        Assert.Equal("Preserve shared content", (await db.ContentItems.SingleAsync()).Content);
        Assert.Single(await db.ContentAttachments.ToListAsync());
        await db.Database.OpenConnectionAsync();
        await using var table = new NpgsqlCommand(
            "SELECT to_regclass('\"DemoRecording\"')::text",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        Assert.Equal(DBNull.Value, await table.ExecuteScalarAsync());
        await using var permissions = new NpgsqlCommand(
            "SELECT COUNT(*) FROM \"RbacPermissionGrants\"",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        Assert.Equal(2L, await permissions.ExecuteScalarAsync());
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task retirement_refuses_to_drop_a_demo_not_represented_by_shared_event_content(bool wrongType)
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        var item = ContentItem.Create(
            ContentType.News,
            "Wrong type",
            "Body",
            DateTime.UtcNow,
            "creator",
            DateTime.UtcNow
        );
        if (wrongType)
        {
            db.ContentItems.Add(item);
            await db.SaveChangesAsync();
        }
        await PrepareLegacy(db, (Guid)item.Id);
        var error = await Assert.ThrowsAsync<PostgresException>(
            () => db.Database.ExecuteSqlRawAsync(ContentPostgresDatabase.Script(Migration))
        );
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        await db.Database.OpenConnectionAsync();
        await using var table = new NpgsqlCommand(
            "SELECT COUNT(*) FROM \"DemoRecording\"",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        Assert.Equal(1L, await table.ExecuteScalarAsync());
        await using var permissions = new NpgsqlCommand(
            "SELECT COUNT(*) FROM \"RbacPermissionGrants\"",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        Assert.Equal(3L, await permissions.ExecuteScalarAsync());
    }
}
