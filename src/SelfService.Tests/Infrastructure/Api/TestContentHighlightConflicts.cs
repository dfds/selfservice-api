using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Api;

public class TestContentHighlightConflicts
{
    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task competing_highlights_return_one_success_and_one_retryable_conflict(bool existingItems)
    {
        await using var database = await ContentPostgresDatabase.Create();
        await using var schema = database.CreateDbContext();
        await schema.Database.ExecuteSqlRawAsync(
            ContentPostgresDatabase.Script("20261112120000_create-content-tables.sql")
        );
        var now = DateTime.UtcNow;
        var news = ContentItem.Create(ContentType.News, "News", "Body", now, "creator", now, ContentStatus.Published);
        var evt = ContentItem.Create(ContentType.Event, "Event", "Body", now, "creator", now, ContentStatus.Published);
        if (existingItems)
        {
            schema.ContentItems.AddRange(news, evt);
            await schema.SaveChangesAsync();
        }
        var barrier = new ConcurrentSaves();
        var options = new DbContextOptionsBuilder<SelfServiceDbContext>()
            .UseNpgsql(schema.Database.GetConnectionString())
            .AddInterceptors(barrier)
            .Options;
        await using var firstDb = new SelfServiceDbContext(options);
        await using var secondDb = new SelfServiceDbContext(options);
        await using var firstApp = ContentApiApplication.Create(firstDb);
        await using var secondApp = ContentApiApplication.Create(secondDb);
        using var first = firstApp.CreateClient();
        using var second = secondApp.CreateClient();
        var requests = existingItems
            ? new[]
            {
                first.PatchAsJsonAsync($"/content/{news.Id}", new { isHighlighted = true }),
                second.PatchAsJsonAsync($"/content/{evt.Id}", new { isHighlighted = true }),
            }
            : new[]
            {
                first.PostAsJsonAsync(
                    "/content",
                    new
                    {
                        type = "News",
                        title = "First",
                        content = "Body",
                        date = now,
                        status = "Published",
                        isHighlighted = true,
                    }
                ),
                second.PostAsJsonAsync(
                    "/content",
                    new
                    {
                        type = "Event",
                        title = "Second",
                        content = "Body",
                        date = now,
                        status = "Published",
                        isHighlighted = true,
                    }
                ),
            };
        var responses = await Task.WhenAll(requests);
        Assert.Single(responses.Where(x => x.IsSuccessStatusCode));
        var conflict = Assert.Single(responses.Where(x => x.StatusCode == HttpStatusCode.Conflict));
        var problem = await conflict.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("retry", problem.GetProperty("detail").GetString()!, StringComparison.OrdinalIgnoreCase);
        schema.ChangeTracker.Clear();
        Assert.Single(await schema.ContentItems.Where(x => x.IsHighlighted).ToListAsync());
        Assert.Equal(existingItems ? 2 : 1, await schema.ContentItems.CountAsync());
        if (existingItems)
        {
            var unchanged = await schema.ContentItems.SingleAsync(x => !x.IsHighlighted);
            Assert.Equal("creator", unchanged.ModifiedBy);
            Assert.Equal(now, unchanged.ModifiedAt, TimeSpan.FromMilliseconds(1));
        }
    }

    private sealed class ConcurrentSaves : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Interlocked.Increment(ref _arrived) == 2)
                _ready.SetResult();
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            return result;
        }
    }
}
