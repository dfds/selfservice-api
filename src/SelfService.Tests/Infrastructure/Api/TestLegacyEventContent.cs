using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyEventContent
{
    [Fact]
    public async Task events_share_content_and_attachments_but_always_project_legacy_demo_category()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var legacy = await ReadResponse(
            await client.PostAsJsonAsync(
                "/events",
                new
                {
                    title = "Event",
                    description = "Body",
                    eventDate = Now.AddDays(1),
                    type = "workshop",
                    attachments = new[]
                    {
                        new
                        {
                            url = "https://example.com",
                            type = "document",
                            description = "Slides",
                        },
                    },
                }
            )
        );
        Assert.Equal("demo", legacy.GetProperty("type").GetString());
        var id = legacy.GetProperty("id").GetString();
        var item = await ReadResponse(await client.GetAsync($"/content/{id}"));
        Assert.Equal("Published", item.GetProperty("status").GetString());
        var attachmentId = item.GetProperty("attachments")[0].GetProperty("id").GetString();
        await client.PatchAsJsonAsync(
            $"/content/{id}",
            new
            {
                title = "New edit",
                frontpageSummary = "Summary",
                isHighlighted = true,
            }
        );
        legacy = await ReadResponse(await client.GetAsync($"/events/{id}"));
        Assert.Equal("New edit", legacy.GetProperty("title").GetString());
        Assert.Single(legacy.GetProperty("attachments").EnumerateArray());
        Assert.Equal(attachmentId, legacy.GetProperty("attachments")[0].GetProperty("id").GetString());
        await client.PostAsJsonAsync($"/events/{id}", new { description = "Old edit", type = "other" });
        item = await ReadResponse(await client.GetAsync($"/content/{id}"));
        Assert.Equal("Summary", item.GetProperty("frontpageSummary").GetString());
        Assert.True(item.GetProperty("isHighlighted").GetBoolean());
        Assert.Single(item.GetProperty("attachments").EnumerateArray());
        await client.PostAsJsonAsync($"/events/{id}", new { attachments = new[] { new { id = attachmentId } } });
        legacy = await ReadResponse(await client.GetAsync($"/events/{id}"));
        Assert.Equal("document", legacy.GetProperty("attachments")[0].GetProperty("type").GetString());
        Assert.Equal("Slides", legacy.GetProperty("attachments")[0].GetProperty("description").GetString());
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/events/{id}", new { attachments = Array.Empty<object>() })).StatusCode
        );
        Assert.Empty(await db.ContentAttachments.ToListAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/events/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/content/{id}")).StatusCode);
        Assert.Empty(await db.Events.ToListAsync());
        Assert.Empty(await db.EventAttachments.ToListAsync());
    }

    [Fact]
    public async Task invalid_attachment_creation_returns_bad_request_without_creating_an_event()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/events",
            new
            {
                title = "Event",
                description = "Body",
                eventDate = Now,
                attachments = new object?[] { null },
            }
        );
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(await db.ContentItems.ToListAsync());
        Assert.Empty(await db.ContentAttachments.ToListAsync());
    }

    [Theory]
    [InlineData("{\"title\":\"Corrupt\",\"attachments\":[null]}")]
    [InlineData("{\"title\":\"Corrupt\",\"attachments\":[{\"url\":\"javascript:alert(1)\",\"type\":\"image\"}]}")]
    public async Task malformed_attachment_updates_are_bad_requests_and_do_not_change_content(string body)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var item = await ReadResponse(
            await client.PostAsJsonAsync(
                "/events",
                new
                {
                    title = "Original",
                    description = "Body",
                    eventDate = Now,
                }
            )
        );
        var path = $"/events/{item.GetProperty("id").GetString()}";
        using var request = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(path, request)).StatusCode);
        item = await ReadResponse(await client.GetAsync(path));
        Assert.Equal("Original", item.GetProperty("title").GetString());
        Assert.Empty(item.GetProperty("attachments").EnumerateArray());
    }

    [Fact]
    public async Task upcoming_uses_exact_time_five_item_limit_and_latest_published_held_item()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        foreach (
            var (title, date, status) in Enumerable
                .Range(1, 7)
                .Select(i => ($"Future {i}", Now.AddMinutes(i), "Published"))
                .Concat(
                    new[]
                    {
                        ("Held", Now, "Published"),
                        ("Older", Now.AddDays(-1), "Published"),
                        ("Hidden past", Now.AddTicks(-1), "Draft"),
                        ("Hidden future", Now.AddSeconds(1), "Draft"),
                    }
                )
        )
            await client.PostAsJsonAsync(
                "/content",
                new
                {
                    type = "Event",
                    title,
                    content = "Body",
                    date,
                    status,
                }
            );
        var response = await ReadResponse(await client.GetAsync("/events/upcoming"));
        Fields(response, "upcomingEvents", "latestHeldEvent", "_links");
        Assert.Equal(
            Enumerable.Range(1, 5).Select(i => $"Future {i}"),
            response.GetProperty("upcomingEvents").EnumerateArray().Select(x => x.GetProperty("title").GetString())
        );
        Assert.Equal("Held", response.GetProperty("latestHeldEvent").GetProperty("title").GetString());
    }

    [Fact]
    public async Task foreign_attachment_and_wrong_content_type_fail_without_partial_changes()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var evt = await ReadResponse(
            await client.PostAsJsonAsync(
                "/content",
                new
                {
                    type = "Event",
                    title = "Original",
                    content = "Body",
                    date = Now,
                    status = "Published",
                }
            )
        );
        var other = await ReadResponse(
            await client.PostAsJsonAsync(
                "/content",
                new
                {
                    type = "News",
                    title = "News",
                    content = "Body",
                    date = Now,
                    status = "Published",
                    attachments = new[] { new { url = "https://example.com", type = "Image" } },
                }
            )
        );
        var eventPath = $"/events/{evt.GetProperty("id").GetString()}";
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await client.PostAsJsonAsync(
                    eventPath,
                    new
                    {
                        title = "Corrupt",
                        attachments = new[]
                        {
                            new
                            {
                                id = other.GetProperty("attachments")[0].GetProperty("id").GetString(),
                                url = "https://example.com/stolen",
                                type = "image",
                            },
                        },
                    }
                )
            ).StatusCode
        );
        evt = await ReadResponse(await client.GetAsync(eventPath));
        Assert.Equal("Original", evt.GetProperty("title").GetString());
        var wrongPath = $"/events/{other.GetProperty("id").GetString()}";
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(wrongPath)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync(wrongPath, new { title = "Corrupt" })).StatusCode
        );
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(wrongPath)).StatusCode);
        Assert.Single(await db.ContentAttachments.ToListAsync());
    }
}
