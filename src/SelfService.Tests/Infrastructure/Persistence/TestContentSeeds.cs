using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SelfService.Domain.Models;
using SelfService.Tests.Infrastructure.Api;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestContentSeeds
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task fresh_seed_path_populates_all_shared_types_without_legacy_content_rows()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var items = await db.ContentItems.Include(x => x.Attachments).ToListAsync();
        Assert.Equal(14, items.Count);
        Assert.Equal(9, items.Count(x => x.Type == ContentType.Event));
        Assert.Equal(3, items.Count(x => x.Type == ContentType.News));
        Assert.Equal(2, items.Count(x => x.Type == ContentType.ReleaseNote));
        Assert.Single(items.Where(x => x.Status == ContentStatus.Draft));
        var highlighted = Assert.Single(items.Where(x => x.IsHighlighted));
        Assert.Equal("a1000000-0000-0000-0000-000000000001", highlighted.Id.ToString());
        Assert.Null(highlighted.FrontpageSummary);
        Assert.Equal(highlighted.Content, highlighted.EffectiveFrontpageSummary);
        Assert.Equal(10, items.Sum(x => x.Attachments.Count));
        Assert.All(items, x => Assert.Equal(DateTimeKind.Utc, x.Date.Kind));
        Assert.Empty(await db.Events.ToListAsync());
        Assert.Empty(await db.NewsItems.ToListAsync());
        Assert.Empty(await db.EventAttachments.ToListAsync());
        Assert.Empty(await db.ReleaseNotes.ToListAsync());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task former_demo_ids_remain_readable_from_content_and_events_after_demo_storage_is_removed()
    {
        await using var factory = new ExternalDatabaseFactory();
        var db = await factory.CreateDbContext();
        var formerDemoIds = new[] { "91e26750-e58e-43f6-ab8e-eba2c8ec7119", "91e26750-e58e-43f6-ab8e-eba2c8ec7999" };
        await db.Database.OpenConnectionAsync();
        await using var table = new NpgsqlCommand(
            "SELECT to_regclass('\"DemoRecording\"')::text",
            (NpgsqlConnection)db.Database.GetDbConnection()
        );
        Assert.Equal(DBNull.Value, await table.ExecuteScalarAsync());
        await using var app = ContentCompatibilityApplication.Create(db);
        using var client = app.CreateClient();
        foreach (var id in formerDemoIds)
        {
            var response = await client.GetAsync($"/content/{id}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var item = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("Event", item.GetProperty("type").GetString());
            Assert.Equal("Published", item.GetProperty("status").GetString());
            item = await client.GetFromJsonAsync<JsonElement>($"/events/{id}");
            Assert.Equal("demo", item.GetProperty("type").GetString());
            Assert.NotEmpty(item.GetProperty("attachments").EnumerateArray());
        }
    }
}
