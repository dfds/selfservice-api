using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;
using SelfService.Tests.Infrastructure.Api;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestStoredSignupPreferences
{
    [Theory]
    [InlineData(
        "{\"signedUpForDemos\":true,\"seenReleaseNoteIds\":[\"keep-me\"],\"nested\":{\"theme\":\"dark\"}}",
        true
    )]
    [InlineData("{\"signedUpForDemos\":false,\"showOnlyMyCapabilities\":true}", false)]
    [InlineData("{\"signedUpForDemos\":true,\"signedUpForEvents\":false}", false)]
    [InlineData("{\"signedUpForDemos\":false,\"signedUpForEvents\":true}", true)]
    [InlineData("{\"signedUpForEvents\":true}", true)]
    [InlineData("{\"showDeletedCapabilities\":true}", false)]
    public async Task reading_existing_preferences_preserves_consent_and_does_not_rewrite_stored_json(
        string json,
        bool optedIn
    )
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        db.Members.Add(new Member(UserId.Parse("foo@bar.com"), "foo@bar.com", "Member", new UserSettings()));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Member\" SET \"UserSettings\" = {json} WHERE \"Id\" = 'foo@bar.com'"
        );
        db.ChangeTracker.Clear();
        await using var app = ContentCompatibilityApplication.Create(db);
        using var client = app.CreateClient();

        var response = await ContentCompatibilityApplication.ReadResponse(await client.GetAsync("/me/settings"));

        Assert.Equal(optedIn, response.GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(response.TryGetProperty("signedUpForDemos", out _));
        await db.SaveChangesAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT \"UserSettings\" FROM \"Member\" WHERE \"Id\" = 'foo@bar.com'";
        Assert.Equal(json, (string)(await command.ExecuteScalarAsync())!);
    }
}
