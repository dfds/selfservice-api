using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestEventSignupMigration
{
    private static string CleanupSql =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ContentOperations", "rename-event-signups.sql"));

    [Fact]
    [Trait("Category", "Integration")]
    public async Task legacy_key_cleanup_is_not_applied_by_startup_migrations()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM \"_migrations\" WHERE script_file = '20261114120000_rename-event-signups.sql'",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        Assert.Equal(0L, await command.ExecuteScalarAsync());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task preference_rename_preserves_opt_ins_opt_outs_other_settings_and_existing_new_values()
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE \"Member\" (\"Id\" TEXT PRIMARY KEY, \"UserSettings\" JSONB NOT NULL)"
        );
        var rows = new Dictionary<string, string>
        {
            ["opt-in"] = """{"signedUpForDemos":true,"seenReleaseNoteIds":["keep-me"],"nested":{"theme":"dark"}}""",
            ["opt-out"] = """{"signedUpForDemos":false,"showOnlyMyCapabilities":true}""",
            ["new-wins"] = """{"signedUpForDemos":true,"signedUpForEvents":false}""",
            ["new-true"] = """{"signedUpForDemos":false,"signedUpForEvents":true}""",
            ["missing"] = """{"showDeletedCapabilities":true}""",
        };
        foreach (var (id, value) in rows)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Member\" VALUES ({id}, {value}::jsonb)");
        await db.Database.ExecuteSqlRawAsync(CleanupSql);
        await db.Database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT \"Id\", \"UserSettings\"::text FROM \"Member\"",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        await using var reader = await command.ExecuteReaderAsync();
        var settings = new Dictionary<string, JsonElement>();
        while (await reader.ReadAsync())
            settings[reader.GetString(0)] = JsonSerializer.Deserialize<JsonElement>(reader.GetString(1));
        Assert.All(settings.Values, value => Assert.False(value.TryGetProperty("signedUpForDemos", out _)));
        Assert.True(settings["opt-in"].GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(settings["opt-out"].GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(settings["new-wins"].GetProperty("signedUpForEvents").GetBoolean());
        Assert.True(settings["new-true"].GetProperty("signedUpForEvents").GetBoolean());
        Assert.Equal("keep-me", settings["opt-in"].GetProperty("seenReleaseNoteIds")[0].GetString());
        Assert.Equal("dark", settings["opt-in"].GetProperty("nested").GetProperty("theme").GetString());
        Assert.True(settings["opt-out"].GetProperty("showOnlyMyCapabilities").GetBoolean());
        Assert.Equal("{\"showDeletedCapabilities\": true}", settings["missing"].GetRawText());
        await reader.DisposeAsync();
        // Run this cleanup after old API instances retire; it is safe to repeat.
        await db.Database.ExecuteSqlRawAsync(CleanupSql);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("signedUpForDemos")]
    [InlineData("signedUpForEvents")]
    public async Task malformed_preferences_abort_without_erasing_other_members_opt_ins(string key)
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var db = database.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TABLE \"Member\" (\"Id\" TEXT PRIMARY KEY, \"UserSettings\" JSONB NOT NULL)"
        );
        var valid = """{"signedUpForDemos":true}""";
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Member\" VALUES ('valid', {valid}::jsonb)");
        var malformed = JsonSerializer.Serialize(new Dictionary<string, string> { [key] = "not-a-boolean" });
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Member\" VALUES ('invalid', {malformed}::jsonb)");
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(CleanupSql));
        Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        await db.Database.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            "SELECT \"UserSettings\"::text FROM \"Member\" WHERE \"Id\" = 'valid'",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        Assert.Contains("signedUpForDemos", (string)(await command.ExecuteScalarAsync())!);
    }
}
