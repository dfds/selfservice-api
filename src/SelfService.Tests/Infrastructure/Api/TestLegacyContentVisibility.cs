using System.Net;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyContentVisibility
{
    [Theory]
    [InlineData("/news", "newsItems", ContentType.News)]
    [InlineData("/events", "events", ContentType.Event)]
    [InlineData("/release-notes", "items", ContentType.ReleaseNote)]
    public async Task ordinary_readers_cannot_list_or_fetch_drafts_through_legacy_routes(
        string route,
        string collection,
        ContentType type
    )
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var draft = ContentItem.Create(type, "Private", "Body", Now, "creator", Now);
        var published = ContentItem.Create(type, "Published", "Body", Now, "creator", Now, ContentStatus.Published);
        db.ContentItems.AddRange(draft, published);
        await db.SaveChangesAsync();
        await using var app = Create(db, manage: false);
        using var client = app.CreateClient();
        var response = await ReadResponse(await client.GetAsync(route));
        var item = Assert.Single(response.GetProperty(collection).EnumerateArray());
        Assert.Equal(published.Id.ToString(), item.GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{route}/{draft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{route}/{published.Id}")).StatusCode);
        Link(item, "self", $"{route}/{published.Id}", "GET");
    }

    [Theory]
    [InlineData("/news")]
    [InlineData("/events")]
    [InlineData("/release-notes")]
    public async Task legacy_routes_still_require_authentication(string route)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(route)).StatusCode);
    }
}
