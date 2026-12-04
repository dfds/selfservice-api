using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Content;

namespace SelfService.Infrastructure.Api.News;

public class LegacyNewsAdapter
{
    private readonly IContentService _content;
    private readonly SystemTime _clock;

    public LegacyNewsAdapter(IContentService content, SystemTime clock)
    {
        _content = content;
        _clock = clock;
    }

    public async Task<IEnumerable<NewsItem>> List(PortalUser user) =>
        (await _content.List(user, ContentType.News, null)).Select(LegacyContentProjection.News).ToArray();

    public async Task<List<NewsItem>> Relevant(PortalUser user) =>
        (await _content.List(user, ContentType.News, ContentStatus.Published))
            .Where(x => x.Date >= _clock.Now.Date)
            .OrderBy(x => x.Date)
            .Select(LegacyContentProjection.News)
            .ToList();

    public async Task<NewsItem> Find(PortalUser user, NewsItemId id) =>
        LegacyContentProjection.News(
            await _content.Find(user, ContentItemId.Parse(id.ToString()), ContentType.News)
                ?? throw new KeyNotFoundException()
        );

    public async Task<NewsItem> Create(PortalUser user, NewsItemCreateRequest request) =>
        LegacyContentProjection.News(
            await _content.Create(
                user,
                new ContentCreation(
                    ContentType.News,
                    request.Title!,
                    request.Body!,
                    request.DueDate,
                    ContentStatus.Published,
                    FrontpageSummary: request.FrontpageSummary
                )
            )
        );

    public async Task<NewsItem> Update(PortalUser user, NewsItemId id, NewsItemUpdateRequest request) =>
        LegacyContentProjection.News(
            await _content.Update(
                user,
                ContentItemId.Parse(id.ToString()),
                new ContentUpdate
                {
                    Title = string.IsNullOrWhiteSpace(request.Title) ? null : request.Title,
                    Content = string.IsNullOrWhiteSpace(request.Body) ? null : request.Body,
                    Date = request.DueDate,
                    ReplaceFrontpageSummary = true,
                    FrontpageSummary = request.FrontpageSummary,
                },
                ContentType.News
            )
        );

    public Task Delete(PortalUser user, NewsItemId id) =>
        _content.Delete(user, ContentItemId.Parse(id.ToString()), ContentType.News);

    public async Task<NewsItem> ToggleHighlight(PortalUser user, NewsItemId id) =>
        LegacyContentProjection.News(
            await _content.ToggleHighlight(user, ContentItemId.Parse(id.ToString()), ContentType.News)
        );
}
