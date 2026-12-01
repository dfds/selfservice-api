using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Content;
using Event = SelfService.Domain.Models.Event;
using EventId = SelfService.Domain.Models.EventId;

namespace SelfService.Infrastructure.Api.Events;

public class LegacyEventAdapter
{
    private readonly IContentService _content;
    private readonly SystemTime _clock;

    public LegacyEventAdapter(IContentService content, SystemTime clock)
    {
        _content = content;
        _clock = clock;
    }

    public async Task<IEnumerable<Event>> List(PortalUser user) =>
        (await _content.List(user, ContentType.Event, null)).Select(LegacyContentProjection.Event).ToArray();

    public async Task<Event> Find(PortalUser user, EventId id) =>
        LegacyContentProjection.Event(await FindItem(user, id));

    private async Task<ContentItem> FindItem(PortalUser user, EventId id) =>
        await _content.Find(user, ContentItemId.Parse(id.ToString()), ContentType.Event)
        ?? throw new KeyNotFoundException();

    public async Task<Event> Create(PortalUser user, EventCreateRequest request) =>
        LegacyContentProjection.Event(
            await _content.Create(
                user,
                new ContentCreation(
                    ContentType.Event,
                    request.Title!,
                    request.Description!,
                    request.EventDate,
                    ContentStatus.Published,
                    Attachments: request
                        .Attachments?.Select(x =>
                            x == null
                                ? throw new ArgumentException("Attachments must not contain null entries.")
                                : new ContentAttachmentInput(
                                    null,
                                    x.Url!,
                                    Enum.Parse<ContentAttachmentType>(x.Type.ToString()),
                                    x.Description
                                )
                        )
                        .ToArray()
                )
            )
        );

    public async Task<Event> Update(PortalUser user, EventId id, EventUpdateRequest request) =>
        LegacyContentProjection.Event(
            await _content.Update(
                user,
                ContentItemId.Parse(id.ToString()),
                item => MapUpdate(item, request),
                ContentType.Event
            )
        );

    private static ContentUpdate MapUpdate(ContentItem item, EventUpdateRequest request)
    {
        var attachments = request
            .Attachments?.Select(input =>
            {
                if (input == null)
                    throw new ArgumentException("Attachments must not contain null entries.");
                var existing =
                    input.Id == null
                        ? null
                        : item.Attachments.SingleOrDefault(x => x.Id == (Guid)input.Id)
                            ?? throw new ArgumentException("Attachment does not belong to this event.");
                // Legacy ID-only entries are retained unchanged. Null descriptions on an update are also preserved.
                if (existing != null && input.Url == null)
                    return new ContentAttachmentInput(
                        existing.Id,
                        existing.Url,
                        existing.AttachmentType,
                        existing.Description
                    );
                return new ContentAttachmentInput(
                    existing?.Id,
                    string.IsNullOrWhiteSpace(input.Url) && existing != null ? existing.Url : input.Url!,
                    Enum.Parse<ContentAttachmentType>(input.Type.ToString()),
                    input.Description ?? existing?.Description
                );
            })
            .ToArray();
        return new ContentUpdate
        {
            Title = string.IsNullOrWhiteSpace(request.Title) ? null : request.Title,
            Content = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description,
            Date = request.EventDate,
            Attachments = attachments,
        };
    }

    public Task Delete(PortalUser user, EventId id) =>
        _content.Delete(user, ContentItemId.Parse(id.ToString()), ContentType.Event);

    public async Task<List<Event>> Upcoming(PortalUser user) =>
        (await _content.List(user, ContentType.Event, ContentStatus.Published))
            .Where(x => x.Date > _clock.Now)
            .OrderBy(x => x.Date)
            .Take(5)
            .Select(LegacyContentProjection.Event)
            .ToList();

    public async Task<Event?> LatestHeld(PortalUser user)
    {
        var item = (await _content.List(user, ContentType.Event, ContentStatus.Published))
            .Where(x => x.Date <= _clock.Now)
            .OrderByDescending(x => x.Date)
            .FirstOrDefault();
        return item == null ? null : LegacyContentProjection.Event(item);
    }
}
