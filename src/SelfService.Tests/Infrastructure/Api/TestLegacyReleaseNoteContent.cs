using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyReleaseNoteContent
{
    [Fact]
    public async Task release_notes_share_ids_and_publication_without_losing_new_fields_or_writing_history()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var legacy = await ReadResponse(
            await client.PostAsJsonAsync(
                "/release-notes",
                new
                {
                    title = " Release ",
                    content = "Body",
                    releaseDate = Now.AddDays(1),
                    isActive = true,
                }
            )
        );
        var id = legacy.GetProperty("id").GetString();
        var item = await ReadResponse(await client.GetAsync($"/content/{id}"));
        Assert.Equal("Published", item.GetProperty("status").GetString());
        Assert.Equal("Release", item.GetProperty("title").GetString());
        await client.PatchAsJsonAsync(
            $"/content/{id}",
            new
            {
                content = "Shared edit",
                frontpageSummary = "Summary",
                isHighlighted = true,
                attachments = new[] { new { url = "https://example.com", type = "Image" } },
            }
        );
        legacy = await ReadResponse(await client.GetAsync($"/release-notes/{id}"));
        Assert.Equal("Shared edit", legacy.GetProperty("content").GetString());
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await client.PutAsJsonAsync(
                    $"/release-notes/{id}",
                    new
                    {
                        title = " Legacy edit ",
                        content = "Body edit",
                        releaseDate = Now,
                        isActive = false,
                    }
                )
            ).StatusCode
        );
        item = await ReadResponse(await client.GetAsync($"/content/{id}"));
        Assert.Equal("Published", item.GetProperty("status").GetString());
        Assert.Equal("Legacy edit", item.GetProperty("title").GetString());
        Assert.True(item.GetProperty("isHighlighted").GetBoolean());
        Assert.Equal("Summary", item.GetProperty("frontpageSummary").GetString());
        Assert.Single(item.GetProperty("attachments").EnumerateArray());
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PostAsync($"/release-notes/{id}/toggle-active", null)).StatusCode
        );
        item = await ReadResponse(await client.GetAsync($"/content/{id}"));
        Assert.Equal("Draft", item.GetProperty("status").GetString());
        Assert.False(item.GetProperty("isHighlighted").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/content/highlighted")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/release-notes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/content/{id}")).StatusCode);
        Assert.Empty(await db.ReleaseNotes.ToListAsync());
        Assert.Empty(await db.ReleaseNoteHistory.ToListAsync());
    }

    [Fact]
    public async Task legacy_lists_preserve_date_order_and_future_publication_but_drafts_are_private()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var draft = ContentItem.Create(ContentType.ReleaseNote, "Draft", "Body", Now, "creator", Now);
        db.ContentItems.AddRange(
            draft,
            ContentItem.Create(
                ContentType.ReleaseNote,
                "Older",
                "Body",
                Now.AddDays(-1),
                "creator",
                Now,
                ContentStatus.Published
            ),
            ContentItem.Create(
                ContentType.ReleaseNote,
                "Future",
                "Body",
                Now.AddDays(10),
                "creator",
                Now,
                ContentStatus.Published
            )
        );
        await db.SaveChangesAsync();
        await using var app = Create(db, manage: false);
        using var client = app.CreateClient();
        var list = await ReadResponse(await client.GetAsync("/release-notes"));
        Assert.Equal(
            new[] { "Future", "Older" },
            list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("title").GetString())
        );
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/release-notes/{draft.Id}")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/release-notes?includeDrafts=false")).StatusCode
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task dedicated_legacy_permissions_remain_independent_of_general_update(bool toggle)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var draft = ContentItem.Create(ContentType.ReleaseNote, "Draft", "Body", Now, "creator", Now);
        db.ContentItems.Add(draft);
        await db.SaveChangesAsync();
        await using var app = Create(
            db,
            manage: false,
            configure: auth =>
            {
                auth.Setup(x => x.IsAuthorizedToToggleReleaseNoteIsActive(It.IsAny<PortalUser>())).ReturnsAsync(toggle);
                auth.Setup(x => x.IsAuthorizedToListDraftReleaseNotes(It.IsAny<PortalUser>())).ReturnsAsync(!toggle);
            }
        );
        using var client = app.CreateClient();
        var path = $"/release-notes/{draft.Id}";
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(
            toggle ? HttpStatusCode.OK : HttpStatusCode.Unauthorized,
            (await client.PostAsync(path + "/toggle-active", null)).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.PatchAsJsonAsync($"/content/{draft.Id}", new { title = "No" })).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (
                await client.PutAsJsonAsync(
                    path,
                    new
                    {
                        title = "No",
                        content = "Body",
                        releaseDate = Now,
                    }
                )
            ).StatusCode
        );
        if (!toggle)
            Assert.Single(
                (await ReadResponse(await client.GetAsync("/release-notes?includeDrafts=true")))
                    .GetProperty("items")
                    .EnumerateArray()
            );
    }

    [Fact]
    public async Task release_routes_reject_cross_type_ids_without_updating_toggling_or_deleting()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var news = ContentItem.Create(ContentType.News, "News", "Body", Now, "creator", Now, ContentStatus.Published);
        db.ContentItems.Add(news);
        await db.SaveChangesAsync();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var path = $"/release-notes/{news.Id}";
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (
                await client.PutAsJsonAsync(
                    path,
                    new
                    {
                        title = "No",
                        content = "No",
                        releaseDate = Now,
                    }
                )
            ).StatusCode
        );
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(path + "/toggle-active", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(path)).StatusCode);
        var item = await ReadResponse(await client.GetAsync($"/content/{news.Id}"));
        Assert.Equal("News", item.GetProperty("title").GetString());
        Assert.Equal("Published", item.GetProperty("status").GetString());
    }
}
