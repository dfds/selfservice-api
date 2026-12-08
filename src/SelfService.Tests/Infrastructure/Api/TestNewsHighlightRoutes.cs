using System.Net;
using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;

namespace SelfService.Tests.Infrastructure.Api;

public class TestNewsHighlightRoutes
{
    private static readonly DateTime CreatedAt = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    private static ContentItem News(bool highlighted) =>
        ContentItem.Create(
            ContentType.News,
            "News",
            "Body",
            CreatedAt.AddDays(1),
            "creator",
            CreatedAt,
            ContentStatus.Published,
            highlighted
        );

    [Fact]
    public async Task highlighting_an_item_clears_the_previous_selection()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var previous = News(true);
        var selected = News(false);
        db.ContentItems.AddRange(previous, selected);
        await db.SaveChangesAsync();
        await using var app = ContentCompatibilityApplication.Create(db);
        using var client = app.CreateClient();

        var response = await client.PostAsync($"/news/{selected.Id}/highlight", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        db.ChangeTracker.Clear();
        var highlighted = await db.ContentItems.SingleAsync(x => x.IsHighlighted);
        Assert.Equal(selected.Id, highlighted.Id);
        Assert.False((await db.ContentItems.SingleAsync(x => x.Id == previous.Id)).IsHighlighted);
    }

    [Fact]
    public async Task toggling_off_does_not_modify_other_items()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var selected = News(true);
        var other = News(false);
        db.ContentItems.AddRange(selected, other);
        await db.SaveChangesAsync();
        await using var app = ContentCompatibilityApplication.Create(db);
        using var client = app.CreateClient();

        var response = await client.PostAsync($"/news/{selected.Id}/highlight", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        db.ChangeTracker.Clear();
        Assert.Empty(await db.ContentItems.Where(x => x.IsHighlighted).ToListAsync());
        var unchanged = await db.ContentItems.SingleAsync(x => x.Id == other.Id);
        Assert.Equal(CreatedAt, unchanged.ModifiedAt);
        Assert.Equal("creator", unchanged.ModifiedBy);
    }

    [Fact]
    public async Task highlighting_a_missing_item_returns_not_found_without_clearing_the_selection()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var selected = News(true);
        db.ContentItems.Add(selected);
        await db.SaveChangesAsync();
        await using var app = ContentCompatibilityApplication.Create(db);
        using var client = app.CreateClient();

        var response = await client.PostAsync($"/news/{Guid.NewGuid()}/highlight", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        db.ChangeTracker.Clear();
        var unchanged = await db.ContentItems.SingleAsync();
        Assert.True(unchanged.IsHighlighted);
        Assert.Equal(CreatedAt, unchanged.ModifiedAt);
        Assert.Equal("creator", unchanged.ModifiedBy);
    }
}
