using System.Text.Json;
using SelfService.Domain.Models;
using SelfService.Domain.Queries;

namespace SelfService.Tests.Infrastructure.Api;

public class TestReleaseNoteRoutes
{
    [Fact]
    public async Task get_release_note_by_id_returns_expected_permissions_on_toggle_active_link()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var stubReleaseNote = ContentItem.Create(
            ContentType.ReleaseNote,
            "Release",
            "Body",
            DateTime.UtcNow,
            "creator",
            DateTime.UtcNow,
            ContentStatus.Published
        );
        db.ContentItems.Add(stubReleaseNote);
        await db.SaveChangesAsync();
        await using var application = ContentCompatibilityApplication.Create(db, manage: false);

        using var client = application.CreateClient();
        var response = await client.GetAsync($"/release-notes/{stubReleaseNote.Id}");

        var content = await response.Content.ReadAsStringAsync();
        var document = JsonSerializer.Deserialize<JsonDocument>(content);

        var allowValues = document
            ?.SelectElement("/_links/toggleIsActive/allow")
            ?.EnumerateArray()
            .Select(x => x.GetString() ?? "")
            .ToArray();

        Assert.Empty(allowValues!);
    }

    [Fact]
    public async Task get_release_note_list_returns_expected_permissions_on_create_link()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var application = ContentCompatibilityApplication.Create(db, manage: false);

        using var client = application.CreateClient();
        var response = await client.GetAsync($"/release-notes");

        var content = await response.Content.ReadAsStringAsync();
        var document = JsonSerializer.Deserialize<JsonDocument>(content);

        var allowValues = document
            ?.SelectElement("/_links/createReleaseNote/allow")
            ?.EnumerateArray()
            .Select(x => x.GetString() ?? "")
            .ToArray();

        Assert.Empty(allowValues!);
    }
}
