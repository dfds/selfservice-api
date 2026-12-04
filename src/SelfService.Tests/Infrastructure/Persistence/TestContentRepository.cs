using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestContentRepository
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task shared_storage_round_trips_types_utc_dates_and_attachment_relationships()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var repository = new ContentRepository(db);
        var item = ContentItem.Create(
            ContentType.Event,
            "Title",
            "Body",
            Now,
            "creator",
            Now,
            attachments: new[]
            {
                new ContentAttachmentInput(null, "https://example.com", ContentAttachmentType.Document, null),
            }
        );
        await repository.Add(item);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var loaded = await repository.Find(item.Id);
        Assert.NotNull(loaded);
        Assert.Equal(ContentType.Event, loaded!.Type);
        Assert.Equal(DateTimeKind.Utc, loaded.Date.Kind);
        Assert.Equal(Now, loaded.Date);
        var attachment = Assert.Single(loaded.Attachments);
        Assert.Equal(item.Id, attachment.ContentItemId);
        Assert.Equal(DateTimeKind.Utc, attachment.CreatedAt.Kind);
        await repository.Remove(loaded);
        await db.SaveChangesAsync();
        Assert.Empty(await db.Set<ContentAttachment>().ToListAsync());
    }

    [Fact]
    public async Task list_filters_drafts_by_per_type_permissions_and_does_not_filter_past_dates()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        var repository = new ContentRepository(db);
        await repository.Add(
            ContentItem.Create(ContentType.News, "Draft news", "Body", Now.AddDays(-1), "creator", Now)
        );
        await repository.Add(ContentItem.Create(ContentType.Event, "Draft event", "Body", Now, "creator", Now));
        await repository.Add(
            ContentItem.Create(
                ContentType.ReleaseNote,
                "Published",
                "Body",
                Now,
                "creator",
                Now,
                ContentStatus.Published
            )
        );
        await db.SaveChangesAsync();
        var items = await repository.List(null, null, new[] { ContentType.News });
        Assert.Equal(2, items.Count);
        Assert.DoesNotContain(items, x => x.Title == "Draft event");
        Assert.Single(await repository.List(ContentType.News, ContentStatus.Draft, new[] { ContentType.News }));
        Assert.Empty(await repository.List(ContentType.Event, ContentStatus.Draft, Array.Empty<ContentType>()));
    }
}
