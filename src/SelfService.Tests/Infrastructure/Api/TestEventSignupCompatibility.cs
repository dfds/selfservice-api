using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestEventSignupCompatibility
{
    private static async Task SeedLegacyPreference(SelfService.Infrastructure.Persistence.SelfServiceDbContext db)
    {
        var member = new Member(UserId.Parse("foo@bar.com"), "foo@bar.com", "Member", new UserSettings());
        db.Members.Add(member);
        await db.SaveChangesAsync();
        var json = """{"signedUpForDemos":true,"seenReleaseNoteIds":["keep-me"],"showOnlyMyCapabilities":true}""";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Member\" SET \"UserSettings\" = {json} WHERE \"Id\" = 'foo@bar.com'"
        );
        db.ChangeTracker.Clear();
    }

    private static async Task<JsonElement> StoredSettings(
        SelfService.Infrastructure.Persistence.SelfServiceDbContext db
    )
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT \"UserSettings\" FROM \"Member\" WHERE \"Id\" = 'foo@bar.com'";
        return JsonSerializer.Deserialize<JsonElement>((string)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task canonical_settings_can_be_read_and_created_for_a_new_authenticated_member()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var defaults = await ReadResponse(await client.GetAsync("/me/settings"));
        Assert.False(defaults.GetProperty("signedUpForEvents").GetBoolean());
        Assert.Empty(await db.Members.ToListAsync());
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/me/settings", new { signedUpForEvents = true })).StatusCode
        );
        db.ChangeTracker.Clear();
        Assert.Single(await db.Members.ToListAsync());
        Assert.True((await StoredSettings(db)).GetProperty("signedUpForEvents").GetBoolean());
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/me/settings")).StatusCode);
    }

    [Fact]
    public async Task old_and_new_signup_routes_use_the_same_service_and_preserve_their_own_self_links()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await SeedLegacyPreference(db);
        await using var app = Create(
            db,
            manage: false,
            configure: auth =>
                auth.Setup(x => x.CanSynchronizeAwsECRAndDatabaseECR(It.IsAny<PortalUser>())).ReturnsAsync(true)
        );
        using var client = app.CreateClient();
        foreach (var route in new[] { "/demos/signups", "/events/signups" })
        {
            var response = await client.GetAsync(route);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await ReadResponse(response);
            var item = Assert.Single(body.GetProperty("items").EnumerateArray());
            Assert.Equal("foo@bar.com", item.GetProperty("email").GetString());
            Link(body, "self", route, "GET");
        }
        var stored = await StoredSettings(db);
        Assert.True(stored.GetProperty("signedUpForDemos").GetBoolean());
        Assert.False(stored.TryGetProperty("signedUpForEvents", out _));
    }

    [Fact]
    public async Task unchanged_frontend_can_read_legacy_profile_and_toggle_preference_without_dual_storage()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await SeedLegacyPreference(db);
        await using var app = Create(db);
        using var client = app.CreateClient();
        foreach (var optedIn in new[] { false, true, false })
        {
            var me = await ReadResponse(await client.GetAsync("/me"));
            var settings = me.GetProperty("personalInformation").GetProperty("userSettings");
            Assert.True(settings.TryGetProperty("signedUpForDemos", out _));
            Assert.False(settings.TryGetProperty("signedUpForEvents", out _));
            var payload = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(settings.GetRawText())!;
            payload["signedUpForDemos"] = JsonSerializer.SerializeToElement(optedIn);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/me/settings", payload)).StatusCode);
            db.ChangeTracker.Clear();
            var stored = await StoredSettings(db);
            Assert.Equal(optedIn, stored.GetProperty("signedUpForEvents").GetBoolean());
            Assert.False(stored.TryGetProperty("signedUpForDemos", out _));
            var canonical = await ReadResponse(await client.GetAsync("/me/settings"));
            Assert.Equal(optedIn, canonical.GetProperty("signedUpForEvents").GetBoolean());
            Assert.False(canonical.TryGetProperty("signedUpForDemos", out _));
            Assert.Equal("keep-me", canonical.GetProperty("seenReleaseNoteIds")[0].GetString());
            Assert.True(canonical.GetProperty("showOnlyMyCapabilities").GetBoolean());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task agreeing_aliases_are_accepted_but_only_canonical_preference_is_stored(bool optedIn)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await SeedLegacyPreference(db);
        await using var app = Create(db);
        using var client = app.CreateClient();
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await client.PostAsJsonAsync(
                    "/me/settings",
                    new { signedUpForEvents = optedIn, signedUpForDemos = optedIn }
                )
            ).StatusCode
        );
        var stored = await StoredSettings(db);
        Assert.Equal(optedIn, stored.GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(stored.TryGetProperty("signedUpForDemos", out _));
    }

    [Theory]
    [InlineData("{\"signedUpForDemos\":true,\"signedUpForEvents\":false}")]
    [InlineData("{\"signedUpForDemos\":false,\"signedUpForEvents\":true}")]
    [InlineData("{\"signedUpForDemos\":null}")]
    [InlineData("{\"signedUpForEvents\":null}")]
    [InlineData("{\"signedUpForDemos\":\"false\"}")]
    public async Task ambiguous_or_invalid_preference_payloads_do_not_overwrite_consent(string payload)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await SeedLegacyPreference(db);
        await using var app = Create(db);
        using var client = app.CreateClient();
        using var request = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/me/settings", request)).StatusCode);
        db.ChangeTracker.Clear();
        var json = await ReadResponse(await client.GetAsync("/me/settings"));
        Assert.True(json.GetProperty("signedUpForEvents").GetBoolean());
        Assert.Equal("keep-me", json.GetProperty("seenReleaseNoteIds")[0].GetString());
    }
}
