using System.Text.Json.Serialization;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Api.Capabilities;

namespace SelfService.Infrastructure.Api.Content;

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
    ContentAttachmentApiResource[] Attachments,
    [property: JsonPropertyName("_links")] ContentItemApiResource.ContentItemLinks Links
)
{
    public record ContentItemLinks(ResourceLink Self);

    public static ContentItemApiResource From(ContentItem item, ContentItemLinks links) =>
        new(
            (Guid)item.Id,
            item.Type,
            item.Title,
            item.Content,
            item.Date,
            item.Status,
            item.FrontpageSummary,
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
                .ToArray(),
            links
        );
}
