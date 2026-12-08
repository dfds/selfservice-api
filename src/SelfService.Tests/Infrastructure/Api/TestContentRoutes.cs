using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Api;

public class TestContentRoutes
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    private static ApiApplication BuildApi(
        SelfServiceDbContext db,
        bool news = true,
        bool events = true,
        bool releases = true
    )
    {
        var auth = new Mock<IAuthorizationService>();
        auth.Setup(x => x.CanCreateNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(news);
        auth.Setup(x => x.CanUpdateNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(news);
        auth.Setup(x => x.CanDeleteNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(news);
        auth.Setup(x => x.CanCreateEvent(It.IsAny<PortalUser>())).ReturnsAsync(events);
        auth.Setup(x => x.CanUpdateEvent(It.IsAny<PortalUser>())).ReturnsAsync(events);
        auth.Setup(x => x.CanDeleteEvent(It.IsAny<PortalUser>())).ReturnsAsync(events);
        auth.Setup(x => x.IsAuthorizedToCreateReleaseNotes(It.IsAny<PortalUser>())).ReturnsAsync(releases);
        auth.Setup(x => x.IsAuthorizedToUpdateReleaseNote(It.IsAny<PortalUser>())).ReturnsAsync(releases);
        auth.Setup(x => x.IsAuthorizedToRemoveReleaseNote(It.IsAny<PortalUser>())).ReturnsAsync(releases);
        return new ApiApplication(overrideDb: true)
            .ConfigureService(services => services.AddSingleton(db))
            .ReplaceService(auth.Object)
            .ReplaceService(new SystemTime(() => Now));
    }

    [Theory]
    [InlineData("News")]
    [InlineData("Event")]
    [InlineData("ReleaseNote")]
    public async Task create_defaults_to_draft_and_round_trips_the_shared_model(string type)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/content",
            new
            {
                type,
                title = "Title",
                content = "Full body",
                date = Now,
            }
        );
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var item = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(type, item.GetProperty("type").GetString());
        Assert.Equal("Draft", item.GetProperty("status").GetString());
        Assert.False(item.TryGetProperty("isActive", out _));
        Assert.Equal("foo@bar.com", item.GetProperty("createdBy").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(response.Headers.Location)).StatusCode);
    }

    [Theory]
    [InlineData("News", true)]
    [InlineData("Event", false)]
    [InlineData("ReleaseNote", false)]
    [InlineData(null, true)]
    public async Task collection_links_reflect_create_permissions_and_preserve_filters(string? type, bool canCreate)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db, news: true, events: false, releases: false);
        using var client = app.CreateClient();
        var path = type == null ? "/content" : $"/content?type={type}&status=Published";
        var list = await client.GetFromJsonAsync<JsonElement>(path);
        var self = list.GetProperty("_links").GetProperty("self");
        Assert.Equal(path, new Uri(self.GetProperty("href").GetString()!).PathAndQuery);
        Assert.Equal("self", self.GetProperty("rel").GetString());
        Assert.Equal(
            canCreate ? new[] { "GET", "POST" } : new[] { "GET" },
            self.GetProperty("allow").EnumerateArray().Select(x => x.GetString())
        );
        ContentCompatibilityApplication.Link(list, "highlighted", "/content/highlighted", "GET");
        Assert.Equal(
            HttpStatusCode.NoContent,
            (
                await client.GetAsync(
                    list.GetProperty("_links").GetProperty("highlighted").GetProperty("href").GetString()
                )
            ).StatusCode
        );
    }

    [Theory]
    [InlineData("News")]
    [InlineData("Event")]
    [InlineData("ReleaseNote")]
    public async Task item_links_are_available_on_all_responses_and_restrict_readers(string type)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var created = await client.PostAsJsonAsync(
            "/content",
            new
            {
                type,
                title = "Title",
                content = "Body",
                date = Now,
                status = "Published",
                isHighlighted = true,
            }
        );
        var path = created.Headers.Location!.AbsolutePath;
        var item = await ContentCompatibilityApplication.ReadResponse(created);
        ContentCompatibilityApplication.Link(item, "self", path, "GET", "PATCH", "DELETE");
        item = await client.GetFromJsonAsync<JsonElement>(
            item.GetProperty("_links").GetProperty("self").GetProperty("href").GetString()
        );
        ContentCompatibilityApplication.Link(item, "self", path, "GET", "PATCH", "DELETE");
        var updated = await client.PatchAsJsonAsync(path, new { title = "Updated" });
        ContentCompatibilityApplication.Link(
            await ContentCompatibilityApplication.ReadResponse(updated),
            "self",
            path,
            "GET",
            "PATCH",
            "DELETE"
        );
        var highlighted = await client.GetFromJsonAsync<JsonElement>("/content/highlighted");
        ContentCompatibilityApplication.Link(highlighted, "self", path, "GET", "PATCH", "DELETE");
        var list = await client.GetFromJsonAsync<JsonElement>("/content");
        ContentCompatibilityApplication.Link(list.GetProperty("items")[0], "self", path, "GET", "PATCH", "DELETE");

        await using var readerApp = BuildApi(db, news: false, events: false, releases: false);
        using var reader = readerApp.CreateClient();
        ContentCompatibilityApplication.Link(await reader.GetFromJsonAsync<JsonElement>(path), "self", path, "GET");
        var readerList = await reader.GetFromJsonAsync<JsonElement>("/content");
        ContentCompatibilityApplication.Link(readerList, "self", "/content", "GET");
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await reader.PatchAsJsonAsync(path, new { title = "Denied" })).StatusCode
        );
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.DeleteAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task item_links_use_independent_permissions_for_each_stored_type(bool canUpdate, bool canDelete)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        db.ContentItems.AddRange(
            Enum.GetValues<ContentType>()
                .Select(type => ContentItem.Create(type, "Title", "Body", Now, "creator", Now, ContentStatus.Published))
        );
        await db.SaveChangesAsync();
        await using var app = ContentCompatibilityApplication.Create(
            db,
            manage: false,
            configure: auth =>
            {
                auth.Setup(x => x.CanUpdateNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(canUpdate);
                auth.Setup(x => x.CanDeleteNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(canDelete);
                // Event permissions intentionally reverse News permissions.
                auth.Setup(x => x.CanUpdateEvent(It.IsAny<PortalUser>())).ReturnsAsync(canDelete);
                auth.Setup(x => x.CanDeleteEvent(It.IsAny<PortalUser>())).ReturnsAsync(canUpdate);
            }
        );
        using var client = app.CreateClient();
        var list = await client.GetFromJsonAsync<JsonElement>("/content");
        foreach (var item in list.GetProperty("items").EnumerateArray())
        {
            var type = item.GetProperty("type").GetString();
            var expected =
                type == "ReleaseNote"
                    ? new[] { "GET" }
                    : new[] { "GET", (type == "News" ? canUpdate : canDelete) ? "PATCH" : "DELETE" };
            var path = $"/content/{item.GetProperty("id").GetString()}";
            ContentCompatibilityApplication.Link(item, "self", path, expected);
            ContentCompatibilityApplication.Link(
                await client.GetFromJsonAsync<JsonElement>(path),
                "self",
                path,
                expected
            );
        }
    }

    private static async Task<string> CreateItem(HttpClient client, string type = "News", string status = "Published")
    {
        var response = await client.PostAsJsonAsync(
            "/content",
            new
            {
                type,
                status,
                title = "Title",
                content = "Full body",
                date = Now,
                frontpageSummary = "Summary",
                attachments = new[] { new { url = "https://example.com", type = "Document" } },
            }
        );
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return response.Headers.Location!.PathAndQuery;
    }

    [Fact]
    public async Task patch_preserves_omitted_fields_clears_explicit_summary_and_reconciles_attachments()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var path = await CreateItem(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(path, new { title = "Changed" })).StatusCode);
        var item = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("Summary", item.GetProperty("frontpageSummary").GetString());
        Assert.Equal("Published", item.GetProperty("status").GetString());
        var attachmentId = item.GetProperty("attachments")[0].GetProperty("id").GetString();
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await client.PatchAsJsonAsync(
                    path,
                    new
                    {
                        frontpageSummary = (string?)null,
                        attachments = new[]
                        {
                            new
                            {
                                id = attachmentId,
                                url = "https://example.com/changed",
                                type = "Recording",
                            },
                        },
                    }
                )
            ).StatusCode
        );
        item = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("frontpageSummary").ValueKind);
        Assert.Equal(attachmentId, item.GetProperty("attachments")[0].GetProperty("id").GetString());
        Assert.Equal("Recording", item.GetProperty("attachments")[0].GetProperty("type").GetString());
        Assert.Equal(
            HttpStatusCode.OK,
            (await client.PatchAsJsonAsync(path, new { attachments = Array.Empty<object>() })).StatusCode
        );
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Empty(await db.ContentAttachments.ToListAsync());
    }

    [Fact]
    public async Task highlight_replaces_across_types_uses_full_content_fallback_and_is_cleared_on_unpublish()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var news = await CreateItem(client);
        var evt = await CreateItem(client, "Event");
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(news, new { isHighlighted = true })).StatusCode);
        Assert.Equal(
            HttpStatusCode.OK,
            (
                await client.PatchAsJsonAsync(evt, new { isHighlighted = true, frontpageSummary = (string?)null })
            ).StatusCode
        );
        var highlighted = await client.GetFromJsonAsync<JsonElement>("/content/highlighted");
        Assert.Equal("Event", highlighted.GetProperty("type").GetString());
        Assert.Equal("Full body", highlighted.GetProperty("frontpageSummary").GetString());
        var old = await client.GetFromJsonAsync<JsonElement>(news);
        Assert.False(old.GetProperty("isHighlighted").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(evt, new { status = "Draft" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync("/content/highlighted")).StatusCode);
    }

    [Theory]
    [InlineData("{\"type\":\"Event\"}")]
    [InlineData("{\"createdBy\":\"someone-else\"}")]
    [InlineData("{\"status\":null}")]
    [InlineData("{\"title\":null}")]
    [InlineData("{\"attachments\":null}")]
    [InlineData("{\"status\":999}")]
    [InlineData("{\"status\":\"Unknown\"}")]
    [InlineData("{\"date\":\"2026-06-15T12:00:00\"}")]
    public async Task invalid_patch_is_rejected_without_mutation(string body)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var path = await CreateItem(client);
        using var request = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsync(path, request)).StatusCode);
        var item = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("Title", item.GetProperty("title").GetString());
        Assert.Equal("Published", item.GetProperty("status").GetString());
    }

    [Fact]
    public async Task drafts_are_visible_only_for_types_the_caller_can_manage_in_lists_and_detail()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var newsDraft = ContentItem.Create(ContentType.News, "News draft", "Body", Now, "creator", Now);
        var eventDraft = ContentItem.Create(ContentType.Event, "Event draft", "Body", Now, "creator", Now);
        var published = ContentItem.Create(
            ContentType.ReleaseNote,
            "Published",
            "Body",
            Now,
            "creator",
            Now,
            ContentStatus.Published
        );
        db.ContentItems.AddRange(newsDraft, eventDraft, published);
        await db.SaveChangesAsync();
        await using var app = BuildApi(db, news: true, events: false, releases: false);
        using var client = app.CreateClient();
        var list = await client.GetFromJsonAsync<JsonElement>("/content");
        Assert.Equal(2, list.GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/content/{newsDraft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/content/{eventDraft.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/content/{published.Id}")).StatusCode);
        list = await client.GetFromJsonAsync<JsonElement>("/content?type=Event&status=Draft");
        Assert.Empty(list.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/content?type=Unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/content?status=99")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.PatchAsJsonAsync($"/content/{eventDraft.Id}", new { title = "Stolen" })).StatusCode
        );
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/content/{eventDraft.Id}")).StatusCode);
    }

    [Fact]
    public async Task foreign_attachment_and_draft_highlight_failures_preserve_the_old_selection_and_content()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var news = await CreateItem(client);
        var evt = await CreateItem(client, "Event");
        await client.PatchAsJsonAsync(news, new { isHighlighted = true });
        var old = await client.GetFromJsonAsync<JsonElement>(news);
        var foreignId = old.GetProperty("attachments")[0].GetProperty("id").GetString();
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await client.PatchAsJsonAsync(
                    evt,
                    new
                    {
                        title = "Changed",
                        isHighlighted = true,
                        attachments = new[]
                        {
                            new
                            {
                                id = foreignId,
                                url = "https://example.com/stolen",
                                type = "Image",
                            },
                        },
                    }
                )
            ).StatusCode
        );
        var target = await client.GetFromJsonAsync<JsonElement>(evt);
        Assert.Equal("Title", target.GetProperty("title").GetString());
        var selected = await client.GetFromJsonAsync<JsonElement>("/content/highlighted");
        Assert.Equal(old.GetProperty("id").GetString(), selected.GetProperty("id").GetString());
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PatchAsJsonAsync(evt, new { status = "Draft", isHighlighted = true })).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (
                await client.PostAsJsonAsync(
                    "/content",
                    new
                    {
                        type = "News",
                        title = "Title",
                        content = "Body",
                        date = Now,
                        isHighlighted = true,
                    }
                )
            ).StatusCode
        );
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(evt, new { isHighlighted = false })).StatusCode);
        selected = await client.GetFromJsonAsync<JsonElement>("/content/highlighted");
        Assert.Equal(old.GetProperty("id").GetString(), selected.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("{\"type\":0,\"title\":\"Title\",\"content\":\"Body\",\"date\":\"2026-06-01T10:00:00Z\"}")]
    [InlineData(
        "{\"type\":\"News\",\"title\":\"Title\",\"content\":\"Body\",\"date\":\"2026-06-01T10:00:00Z\",\"attachments\":[null]}"
    )]
    [InlineData(
        "{\"type\":\"News\",\"title\":\"Title\",\"content\":\"Body\",\"date\":\"2026-06-01T10:00:00Z\",\"createdBy\":\"spoofed\"}"
    )]
    [InlineData(
        "{\"type\":\"News\",\"title\":\"Title\",\"content\":\"Body\",\"date\":\"2026-06-01T10:00:00Z\",\"attachments\":[{\"url\":\"javascript:alert(1)\",\"type\":\"Image\"}]}"
    )]
    public async Task invalid_creation_is_rejected_without_inserting_content(string body)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        using var request = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/content", request)).StatusCode);
        Assert.Empty(await db.ContentItems.ToListAsync());
    }

    [Fact]
    public async Task openapi_describes_the_same_content_enum_values_as_the_wire_contract()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var schema = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var enums = schema.GetProperty("components").GetProperty("schemas");
        Assert.Equal(
            new[] { "News", "Event", "ReleaseNote" },
            enums.GetProperty("ContentType").GetProperty("enum").EnumerateArray().Select(x => x.GetString())
        );
        Assert.Equal(
            new[] { "Draft", "Published" },
            enums.GetProperty("ContentStatus").GetProperty("enum").EnumerateArray().Select(x => x.GetString())
        );
    }

    [Fact]
    public async Task offset_dates_are_normalized_to_utc_and_do_not_expire_the_highlight()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db);
        using var client = app.CreateClient();
        var path = await CreateItem(client);
        var response = await client.PatchAsJsonAsync(
            path,
            new { date = "2020-06-15T14:30:00+02:00", isHighlighted = true }
        );
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var item = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("2020-06-15T12:30:00Z", item.GetProperty("date").GetString());
        var selected = await client.GetFromJsonAsync<JsonElement>("/content/highlighted");
        Assert.Equal(item.GetProperty("id").GetString(), selected.GetProperty("id").GetString());
    }

    [Fact]
    public async Task routes_require_authentication_and_creation_requires_the_requested_type_permission()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = BuildApi(db, news: false, events: false, releases: false);
        using var client = app.CreateClient();
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (
                await client.PostAsJsonAsync(
                    "/content",
                    new
                    {
                        type = "News",
                        title = "Title",
                        content = "Body",
                        date = Now,
                    }
                )
            ).StatusCode
        );
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/content")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/content/highlighted")).StatusCode);
    }
}
