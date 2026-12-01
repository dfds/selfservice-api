using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyNewsContracts
{
    [Fact]
    public async Task news_preserves_fields_links_update_omissions_and_highlight_toggle()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/news",
            new
            {
                title = "News",
                body = "Body",
                dueDate = Now.AddDays(1),
                frontpageSummary = "Summary",
            }
        );
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = await ReadResponse(response);
        Fields(
            item,
            "id",
            "title",
            "body",
            "frontpageSummary",
            "dueDate",
            "isHighlighted",
            "isRelevant",
            "createdBy",
            "createdAt",
            "modifiedAt",
            "_links"
        );
        var path = $"/news/{item.GetProperty("id").GetString()}";
        Link(item, "self", path, "GET", "POST", "DELETE");
        Assert.Equal(JsonValueKind.Null, item.GetProperty("modifiedAt").ValueKind);
        db.ChangeTracker.Clear();
        item = await ReadResponse(
            await client.PostAsJsonAsync(
                path,
                new
                {
                    title = " ",
                    body = "",
                    dueDate = (DateTime?)null,
                }
            )
        );
        Assert.Equal("News", item.GetProperty("title").GetString());
        Assert.Equal("Body", item.GetProperty("body").GetString());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("frontpageSummary").ValueKind);
        item = await ReadResponse(await client.PostAsync(path + "/highlight", null));
        Assert.True(item.GetProperty("isHighlighted").GetBoolean());
        item = await ReadResponse(await client.PostAsync(path + "/highlight", null));
        Assert.False(item.GetProperty("isHighlighted").GetBoolean());
        var list = await ReadResponse(await client.GetAsync("/news"));
        Fields(list, "newsItems", "_links");
        Link(list, "self", "/news", "GET", "POST");
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
    }

}
