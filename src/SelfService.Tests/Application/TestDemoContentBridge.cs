using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Application;

public class TestDemoContentBridge
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task recording_creation_preserves_the_event_id_and_attachments_in_shared_storage()
    {
        await using var factory = await ContentPostgresDatabase.Create();
        await using var db = factory.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE "DemoRecording" ("Id" uuid PRIMARY KEY, "RecordingDate" timestamp, "Title" text,
            "Description" text, "RecordingUrl" text, "SlidesUrl" text, "CreatedBy" text, "CreatedAt" timestamp);
            """
        );
        await using var transaction = await db.Database.BeginTransactionAsync();
        var service = new DemoRecordingService(
            NullLogger<DemoRecordingService>.Instance,
            new DemoRecordingRepository(db),
            new ContentRepository(db)
        );
        var demo = A.DemoRecording.Build();
        await service.AddDemoRecording(demo);
        await db.SaveChangesAsync();
        var item = await db.ContentItems.Include(x => x.Attachments).SingleAsync();
        Assert.Equal(Guid.Parse(demo.Id.ToString()), (Guid)item.Id);
        Assert.Equal(demo.Title, item.Title);
        Assert.NotEmpty(item.Attachments);
        Assert.Equal(SelfService.Domain.Models.ContentType.Event, item.Type);
    }
}
