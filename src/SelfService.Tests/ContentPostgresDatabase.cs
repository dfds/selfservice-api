using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests;

// Owns a generated test-only schema: integration tests never clear the seeded application tables.
public sealed class ContentPostgresDatabase : IAsyncDisposable
{
    private readonly string _schema = "content_test_" + Guid.NewGuid().ToString("N");
    private readonly string _connectionString;
    private bool _created;

    private ContentPostgresDatabase()
    {
        var connection = new NpgsqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("SS_CONNECTION_STRING")
                ?? "User ID=postgres;Password=p;Host=localhost;Port=5432;Database=db;"
        )
        {
            SearchPath = _schema,
        };
        _connectionString = connection.ConnectionString;
    }

    public SelfServiceDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<SelfServiceDbContext>().UseNpgsql(_connectionString).Options);

    public static string Script(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ContentMigrationScripts", name));

    public static async Task<ContentPostgresDatabase> Create(bool legacy = false, bool shared = true)
    {
        var database = new ContentPostgresDatabase();
        try
        {
            await using var db = database.CreateDbContext();
            // Identifier is generated here, never supplied by a caller or an environment variable.
            await db.Database.ExecuteSqlRawAsync("CREATE SCHEMA \"" + database._schema + "\"");
            database._created = true;
            if (legacy)
            {
                foreach (
                    var script in new[]
                    {
                        "20260407120000_create-events-tables.sql",
                        "20260422100000_create-news-table.sql",
                        "20260805100000_add-frontpage-summary-to-news-item.sql",
                        "20250624195214_add-table-for-release-notes.sql",
                        "20250716110416_drop-release-note-history-foreign-key.sql",
                    }
                )
                    await db.Database.ExecuteSqlRawAsync(Script(script));
            }
            if (shared)
                await db.Database.ExecuteSqlRawAsync(Script("20261112120000_create-content-tables.sql"));
            return database;
        }
        catch
        {
            await database.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_created)
            return;
        await using var db = CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("DROP SCHEMA \"" + _schema + "\" CASCADE");
        _created = false;
    }
}
