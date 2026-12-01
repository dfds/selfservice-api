using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Api.Me;

namespace SelfService.Tests.Infrastructure.Api;

public class TestContentCleanupRoutes
{
    [Theory]
    [InlineData("/news")]
    [InlineData("/news/relevant")]
    [InlineData("/events")]
    [InlineData("/events/upcoming")]
    [InlineData("/release-notes")]
    [InlineData("/demos/signups")]
    public async Task retired_routes_are_absent(string route)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = ContentApiApplication.Create(db);
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(route)).StatusCode);
    }

    [Fact]
    public async Task legacy_signup_input_is_rejected_rather_than_silently_disabling_consent()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = ContentApiApplication.Create(db);
        using var client = app.CreateClient();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/me/settings", new { signedUpForDemos = true })).StatusCode
        );
    }

    [Fact]
    public async Task canonical_settings_can_be_read_and_created_for_a_new_member()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = ContentApiApplication.Create(db);
        using var client = app.CreateClient();
        var defaults = await ContentApiApplication.ReadResponse(await client.GetAsync("/me/settings"));
        Assert.False(defaults.GetProperty("signedUpForEvents").GetBoolean());
        Assert.Empty(db.Members);
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/me/settings", new { signedUpForEvents = true })).StatusCode
        );
        var settings = await ContentApiApplication.ReadResponse(await client.GetAsync("/me/settings"));
        Assert.True(settings.GetProperty("signedUpForEvents").GetBoolean());
        Assert.Single(db.Members);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/me/settings")).StatusCode);
    }

    [Fact]
    public async Task openapi_contains_no_retired_content_routes_or_resources()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = ContentApiApplication.Create(db);
        using var client = app.CreateClient();
        var schema = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var paths = schema.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/content", out _));
        Assert.True(paths.TryGetProperty("/events/signups", out _));
        Assert.DoesNotContain(
            paths.EnumerateObject(),
            x => x.Name.StartsWith("/news") || x.Name.StartsWith("/release-notes") || x.Name.StartsWith("/demos")
        );
        Assert.DoesNotContain(
            paths.EnumerateObject(),
            x => x.Name.StartsWith("/events") && x.Name != "/events/signups"
        );
        var resources = schema.GetProperty("components").GetProperty("schemas");
        Assert.False(resources.TryGetProperty("NewsItemApiResource", out _));
        Assert.False(resources.TryGetProperty("ReleaseNoteApiResource", out _));
        Assert.False(resources.TryGetProperty("EventApiResource", out _));
    }

    [Fact]
    public void profile_uses_the_canonical_signup_name()
    {
        var resource = JsonSerializer.SerializeToElement(
            new MyUserSettingsApiResource(new UserSettings { SignedUpForEvents = true }),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );
        Assert.True(resource.GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(resource.TryGetProperty("signedUpForDemos", out _));
    }
}
