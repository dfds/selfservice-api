using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Api.Me;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestEventSignups
{
    private static UserSettings Settings(bool optedIn) =>
        JsonSerializer.Deserialize<UserSettings>(
            $"{{\"signedUpForEvents\":{optedIn.ToString().ToLowerInvariant()},\"seenReleaseNoteIds\":[\"keep-me\"]}}"
        )!;

    [Fact]
    public async Task event_signup_list_returns_only_opted_in_members_with_the_new_self_link()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        db.Members.AddRange(
            new Member(UserId.Parse("yes@example.com"), "yes@example.com", "Opted in", Settings(true)),
            new Member(UserId.Parse("no@example.com"), "no@example.com", "Opted out", Settings(false))
        );
        await db.SaveChangesAsync();
        await using var app = Create(
            db,
            manage: false,
            configure: auth =>
                auth.Setup(x => x.CanSynchronizeAwsECRAndDatabaseECR(It.IsAny<PortalUser>())).ReturnsAsync(true)
        );
        using var client = app.CreateClient();
        var response = await client.GetAsync("/events/signups");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadResponse(response);
        var member = Assert.Single(json.GetProperty("items").EnumerateArray());
        Assert.Equal("yes@example.com", member.GetProperty("email").GetString());
        Assert.Equal("Opted in", member.GetProperty("name").GetString());
        Link(json, "self", "/events/signups", "GET");
    }

    [Fact]
    public async Task unused_demo_recording_crud_routes_remain_retired()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        foreach (
            var (method, path) in new[]
            {
                ("GET", "/demos"),
                ("POST", "/demos"),
                ("GET", $"/demos/{id}"),
                ("POST", $"/demos/{id}"),
                ("DELETE", $"/demos/{id}"),
            }
        )
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (method == "POST")
                request.Content = JsonContent.Create(new { });
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task openapi_exposes_signup_alias_and_canonical_settings_without_demo_crud()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        Assert.True(document.GetProperty("paths").TryGetProperty("/events/signups", out _));
        Assert.True(document.GetProperty("paths").TryGetProperty("/demos/signups", out _));
        Assert.False(document.GetProperty("paths").TryGetProperty("/demos", out _));
        Assert.DoesNotContain(document.GetProperty("paths").EnumerateObject(), x => x.Name.StartsWith("/demos/{"));
        var settings = document
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("UserSettings")
            .GetProperty("properties");
        Assert.True(settings.TryGetProperty("signedUpForEvents", out _));
        Assert.False(settings.TryGetProperty("signedUpForDemos", out _));
    }

    [Theory]
    [InlineData("/events/signups")]
    [InlineData("/demos/signups")]
    public async Task event_signup_list_preserves_admin_authorization_and_authentication(string route)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        // Editing Events alone must not grant access to members' email addresses.
        await using var app = Create(db, manage: true);
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(route)).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(route)).StatusCode);
    }

    [Fact]
    public async Task event_opt_in_uses_canonical_storage_and_a_compatible_legacy_profile_projection()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var id = UserId.Parse("foo@bar.com");
        db.Members.Add(new Member(id, "foo@bar.com", "Member", new UserSettings()));
        await db.SaveChangesAsync();
        await using var app = Create(db);
        using var client = app.CreateClient();
        foreach (var optedIn in new[] { true, false })
        {
            var response = await client.PostAsJsonAsync(
                "/me/settings",
                new { signedUpForEvents = optedIn, seenReleaseNoteIds = new[] { "keep-me" } }
            );
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            db.ChangeTracker.Clear();
            var member = await db.Members.SingleAsync(x => x.Id == id);
            var stored = JsonSerializer.SerializeToElement(member.UserSettings);
            Assert.Equal(optedIn, stored.GetProperty("signedUpForEvents").GetBoolean());
            Assert.False(stored.TryGetProperty("signedUpForDemos", out _));
            Assert.Equal("keep-me", stored.GetProperty("seenReleaseNoteIds")[0].GetString());
            var resource = JsonSerializer.SerializeToElement(
                new MyUserSettingsApiResource(member.UserSettings),
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
            );
            Assert.Equal(optedIn, resource.GetProperty("signedUpForDemos").GetBoolean());
            Assert.False(resource.TryGetProperty("signedUpForEvents", out _));
            var canonical = await ReadResponse(await client.GetAsync("/me/settings"));
            Assert.Equal(optedIn, canonical.GetProperty("signedUpForEvents").GetBoolean());
            Assert.False(canonical.TryGetProperty("signedUpForDemos", out _));
        }
    }
}
