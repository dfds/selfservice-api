using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;

namespace SelfService.Tests.Infrastructure.Api;

public class TestLegacyEventValidation
{
    [Theory]
    [InlineData("null")]
    [InlineData(
        "{\"id\":\"ca000000-0000-0000-0000-000000000001\",\"url\":\"https://example.com\",\"type\":\"document\"}"
    )]
    public async Task invalid_attachments_do_not_partially_update_an_event(string attachment)
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var now = ContentCompatibilityApplication.Now;
        var item = ContentItem.Create(
            ContentType.Event,
            "Original",
            "Body",
            now,
            "creator",
            now,
            ContentStatus.Published
        );
        db.ContentItems.Add(item);
        await db.SaveChangesAsync();
        await using var app = ContentCompatibilityApplication.Create(db);
        using var client = app.CreateClient();
        using var body = new StringContent(
            "{\"title\":\"Changed\",\"attachments\":[" + attachment + "]}",
            Encoding.UTF8,
            "application/json"
        );

        var response = await client.PostAsync($"/events/{item.Id}", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        db.ChangeTracker.Clear();
        var unchanged = await db.ContentItems.Include(x => x.Attachments).SingleAsync();
        Assert.Equal("Original", unchanged.Title);
        Assert.Equal("creator", unchanged.ModifiedBy);
        Assert.Equal(now, unchanged.ModifiedAt);
        Assert.Empty(unchanged.Attachments);
    }

    [Fact]
    public async Task upcoming_events_are_published_sorted_limited_and_include_the_latest_held_event()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var now = ContentCompatibilityApplication.Now;
        foreach (var day in new[] { 7, 2, -3, 5, 1, 4, -1, 6, 3 })
            db.ContentItems.Add(
                ContentItem.Create(
                    ContentType.Event,
                    day.ToString(),
                    "Body",
                    now.AddDays(day),
                    "creator",
                    now,
                    ContentStatus.Published
                )
            );
        db.ContentItems.Add(ContentItem.Create(ContentType.Event, "Draft", "Body", now.AddHours(1), "creator", now));
        await db.SaveChangesAsync();
        await using var app = ContentCompatibilityApplication.Create(db);
        using var client = app.CreateClient();

        var response = await client.GetFromJsonAsync<JsonElement>("/events/upcoming");

        Assert.Equal(
            new[] { "1", "2", "3", "4", "5" },
            response.GetProperty("upcomingEvents").EnumerateArray().Select(x => x.GetProperty("title").GetString())
        );
        Assert.Equal("-1", response.GetProperty("latestHeldEvent").GetProperty("title").GetString());
    }
}
