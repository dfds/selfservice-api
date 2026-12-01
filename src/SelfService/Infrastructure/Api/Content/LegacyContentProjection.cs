using SelfService.Domain.Models;
using EventId = SelfService.Domain.Models.EventId;

namespace SelfService.Infrastructure.Api.Content;

// Detached legacy views keep the existing resource factory and wire contracts intact.
// These objects are never attached to the old persistence sets.
internal static class LegacyContentProjection
{
    public static ReleaseNote ReleaseNote(ContentItem item) =>
        new(
            ReleaseNoteId.Parse(item.Id.ToString()),
            item.Title,
            item.Date,
            item.Content,
            item.CreatedAt,
            item.CreatedBy,
            item.ModifiedAt,
            item.ModifiedBy,
            item.Status == ContentStatus.Published,
            1
        );

    public static SelfService.Domain.Models.Event Event(ContentItem item)
    {
        var result = new SelfService.Domain.Models.Event(
            EventId.Parse(item.Id.ToString()),
            item.Date,
            item.Title,
            item.Content,
            EventType.Demo,
            item.CreatedBy,
            item.CreatedAt
        );
        foreach (var attachment in item.Attachments)
            result.AddAttachment(
                new EventAttachment(
                    EventAttachmentId.Parse(attachment.Id.ToString()),
                    result.Id,
                    attachment.Url,
                    Enum.Parse<EventAttachmentType>(attachment.AttachmentType.ToString()),
                    attachment.Description,
                    attachment.CreatedAt
                )
            );
        return result;
    }

    public static NewsItem News(ContentItem item)
    {
        var news = new NewsItem(
            NewsItemId.Parse(item.Id.ToString()),
            item.Title,
            item.Content,
            item.Date,
            item.IsHighlighted,
            item.CreatedBy,
            item.CreatedAt,
            item.FrontpageSummary
        );
        if (item.ModifiedAt != item.CreatedAt || item.ModifiedBy != item.CreatedBy)
            news.Update(null, null, null, item.ModifiedAt, item.FrontpageSummary);
        return news;
    }
}
