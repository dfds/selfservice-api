using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyNewsContent
{
    [Fact]
    public async Task news_and_content_share_ids_updates_attachments_and_highlighting_across_types()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var legacy = await ReadResponse(
            await client.PostAsJsonAsync(
                "/news",
                new
                {
                    title = "News",
                    body = "Body",
                    dueDate = Now.AddDays(1),
                }
            )
        );
        var id = legacy.GetProperty("id").GetString();
        var shared = await client.GetAsync($"/content/{id}");
        Assert.Equal(HttpStatusCode.OK, shared.StatusCode);
        var item = await ReadResponse(shared);
        Assert.Equal("Published", item.GetProperty("status").GetString());
        await client.PatchAsJsonAsync(
            $"/content/{id}",
            new
            {
                content = "Shared edit",
                frontpageSummary = "New summary",
                attachments = new[] { new { url = "https://example.com", type = "Document" } },
            }
        );
        legacy = await ReadResponse(await client.GetAsync($"/news/{id}"));
        Assert.Equal("Shared edit", legacy.GetProperty("body").GetString());
        await client.PostAsJsonAsync($"/news/{id}", new { title = "Legacy edit" });
        item = await ReadResponse(await client.GetAsync($"/content/{id}"));
        Assert.Single(item.GetProperty("attachments").EnumerateArray());
        Assert.Equal("Published", item.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("frontpageSummary").ValueKind);
        var evt = await ReadResponse(
            await client.PostAsJsonAsync(
                "/content",
                new
                {
                    type = "Event",
                    title = "Event",
                    content = "Event body",
                    date = Now,
                    status = "Published",
                    isHighlighted = true,
                }
            )
        );
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/news/{id}/highlight", null)).StatusCode);
        var highlighted = await ReadResponse(await client.GetAsync("/content/highlighted"));
        Assert.Equal(id, highlighted.GetProperty("id").GetString());
        Assert.Equal("Shared edit", highlighted.GetProperty("frontpageSummary").GetString());
        evt = await ReadResponse(await client.GetAsync($"/content/{evt.GetProperty("id").GetString()}"));
        Assert.False(evt.GetProperty("isHighlighted").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/news/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/content/{id}")).StatusCode);
        Assert.Empty(await db.NewsItems.ToListAsync());
    }

    [Fact]
    public async Task legacy_highlight_cannot_promote_a_draft_implicitly()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var draft = ContentItem.Create(ContentType.News, "Draft", "Body", Now, "creator", Now);
        db.ContentItems.Add(draft);
        await db.SaveChangesAsync();
        await using var app = Create(db);
        using var client = app.CreateClient();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostAsync($"/news/{draft.Id}/highlight", null)).StatusCode
        );
        var item = await ReadResponse(await client.GetAsync($"/content/{draft.Id}"));
        Assert.Equal("Draft", item.GetProperty("status").GetString());
        Assert.False(item.GetProperty("isHighlighted").GetBoolean());
    }

    [Fact]
    public async Task relevant_news_excludes_drafts_and_expired_items_and_orders_by_expiry()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        foreach (
            var (title, date, status) in new[]
            {
                ("Later", Now.Date.AddDays(2), "Published"),
                ("Expired", Now.Date.AddTicks(-1), "Published"),
                ("Today", Now.Date, "Published"),
                ("Draft", Now.AddDays(1), "Draft"),
            }
        )
            await client.PostAsJsonAsync(
                "/content",
                new
                {
                    type = "News",
                    title,
                    content = "Body",
                    date,
                    status,
                }
            );
        var response = await ReadResponse(await client.GetAsync("/news/relevant"));
        Assert.Equal(
            new[] { "Today", "Later" },
            response.GetProperty("newsItems").EnumerateArray().Select(x => x.GetProperty("title").GetString())
        );
        Link(response, "self", "/news/relevant", "GET");
    }

    [Fact]
    public async Task news_routes_reject_other_content_types_without_touching_them()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var item = await ReadResponse(
            await client.PostAsJsonAsync(
                "/content",
                new
                {
                    type = "Event",
                    title = "Event",
                    content = "Body",
                    date = Now,
                    status = "Published",
                }
            )
        );
        var path = $"/news/{item.GetProperty("id").GetString()}";
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(path, new { title = "Wrong" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(path + "/highlight", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(path)).StatusCode);
        item = await ReadResponse(await client.GetAsync($"/content/{item.GetProperty("id").GetString()}"));
        Assert.Equal("Event", item.GetProperty("title").GetString());
    }
}
