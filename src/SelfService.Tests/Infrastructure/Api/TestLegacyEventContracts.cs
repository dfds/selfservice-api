using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyEventContracts
{
    [Fact]
    public async Task events_preserve_demo_shape_attachment_ids_omission_semantics_and_methods()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/events",
            new
            {
                title = "Demo",
                description = "Body",
                eventDate = Now.AddDays(1),
                type = "demo",
                attachments = new[]
                {
                    new
                    {
                        url = "https://example.com/slides",
                        type = "document",
                        description = "Slides",
                    },
                },
            }
        );
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = await ReadResponse(response);
        Fields(
            item,
            "id",
            "title",
            "description",
            "eventDate",
            "type",
            "createdBy",
            "createdAt",
            "isUpcoming",
            "attachments",
            "_links"
        );
        Assert.Equal("demo", item.GetProperty("type").GetString());
        var attachment = item.GetProperty("attachments")[0];
        Fields(attachment, "id", "url", "type", "description", "createdAt");
        var id = attachment.GetProperty("id").GetString();
        var path = $"/events/{item.GetProperty("id").GetString()}";
        Link(item, "self", path, "GET", "POST", "DELETE");
        db.ChangeTracker.Clear();
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsJsonAsync(path, new { title = "", description = " " })).StatusCode
        );
        db.ChangeTracker.Clear();
        item = await ReadResponse(await client.GetAsync(path));
        Assert.Equal("Demo", item.GetProperty("title").GetString());
        Assert.Equal(id, item.GetProperty("attachments")[0].GetProperty("id").GetString());
        db.ChangeTracker.Clear();
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await client.PostAsJsonAsync(
                    path,
                    new
                    {
                        attachments = new[]
                        {
                            new
                            {
                                id,
                                url = "https://example.com/new",
                                type = "recording",
                                description = (string?)null,
                            },
                        },
                    }
                )
            ).StatusCode
        );
        db.ChangeTracker.Clear();
        item = await ReadResponse(await client.GetAsync(path));
        Assert.Equal("Slides", item.GetProperty("attachments")[0].GetProperty("description").GetString());
        Assert.Equal("recording", item.GetProperty("attachments")[0].GetProperty("type").GetString());
        var list = await ReadResponse(await client.GetAsync("/events"));
        Fields(list, "events", "_links");
        Link(list, "self", "/events", "GET", "POST");
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("/news", "{\"title\":\"Title\",\"body\":\"Body\",\"dueDate\":\"2026-06-01T10:00:00Z\"}")]
    [InlineData(
        "/events",
        "{\"title\":\"Title\",\"description\":\"Body\",\"eventDate\":\"2026-06-01T10:00:00Z\",\"type\":\"demo\"}"
    )]
    [InlineData(
        "/release-notes",
        "{\"title\":\"Title\",\"content\":\"Body\",\"releaseDate\":\"2026-06-01T10:00:00Z\"}"
    )]
    public async Task legacy_mutations_still_use_unauthorized_not_forbidden(string route, string body)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db, manage: false);
        using var client = app.CreateClient();
        using var request = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(route, request)).StatusCode);
    }
}
