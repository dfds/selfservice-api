using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyReleaseNoteContracts
{
    [Fact]
    public async Task release_notes_preserve_active_defaults_put_response_and_action_links()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/release-notes",
            new
            {
                title = " Release ",
                content = "Body",
                releaseDate = Now.AddDays(2),
            }
        );
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = await ReadResponse(response);
        Fields(
            item,
            "id",
            "title",
            "content",
            "releaseDate",
            "createdBy",
            "createdAt",
            "modifiedBy",
            "modifiedAt",
            "isActive",
            "_links"
        );
        Assert.Equal("Release", item.GetProperty("title").GetString());
        Assert.False(item.GetProperty("isActive").GetBoolean());
        var path = $"/release-notes/{item.GetProperty("id").GetString()}";
        Link(item, "self", path, "GET");
        Link(item, "toggleIsActive", path + "/toggle-active", "POST");
        Link(item, "remove", path, "DELETE");
        var list = await ReadResponse(await client.GetAsync("/release-notes"));
        Fields(list, "items", "_links");
        Assert.Empty(list.GetProperty("items").EnumerateArray());
        Link(list, "createReleaseNote", "/release-notes", "POST");
        list = await ReadResponse(await client.GetAsync("/release-notes?includeDrafts=false"));
        Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await client.PutAsJsonAsync(
                    path,
                    new
                    {
                        title = "Edited",
                        content = "New body",
                        releaseDate = Now,
                        isActive = true,
                    }
                )
            ).StatusCode
        );
        item = await ReadResponse(await client.GetAsync(path));
        Assert.False(item.GetProperty("isActive").GetBoolean());
        Assert.Equal("Edited", item.GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(path + "/toggle-active", null)).StatusCode);
        list = await ReadResponse(await client.GetAsync("/release-notes"));
        Assert.True(list.GetProperty("items")[0].GetProperty("isActive").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path)).StatusCode);
    }

}
