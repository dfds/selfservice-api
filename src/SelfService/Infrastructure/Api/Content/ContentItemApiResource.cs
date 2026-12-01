using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Api.Content;

public record ContentAttachmentApiResource(
    Guid Id,
    string Url,
    ContentAttachmentType Type,
    string? Description,
    DateTime CreatedAt
);

public record ContentItemApiResource(
    Guid Id,
    ContentType Type,
    string Title,
    string Content,
    DateTime Date,
    ContentStatus Status,
    string? FrontpageSummary,
    bool IsHighlighted,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime ModifiedAt,
    string ModifiedBy,
    ContentAttachmentApiResource[] Attachments
)
{
    public static ContentItemApiResource From(ContentItem item, bool highlightedProjection = false) =>
        new(
            (Guid)item.Id,
            item.Type,
            item.Title,
            item.Content,
            item.Date,
            item.Status,
            highlightedProjection ? item.EffectiveFrontpageSummary : item.FrontpageSummary,
            item.IsHighlighted,
            item.CreatedAt,
            item.CreatedBy,
            item.ModifiedAt,
            item.ModifiedBy,
            item.Attachments.OrderBy(x => x.CreatedAt)
                .ThenBy(x => x.Id)
                .Select(x => new ContentAttachmentApiResource(
                    x.Id,
                    x.Url,
                    x.AttachmentType,
                    x.Description,
                    x.CreatedAt
                ))
                .ToArray()
        );
}

public record ContentListApiResource(ContentItemApiResource[] Items);
