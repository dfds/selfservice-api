using SelfService.Domain.Models;

namespace SelfService.Domain.Services;

public record ContentCreation(
    ContentType Type,
    string Title,
    string Content,
    DateTime Date,
    ContentStatus Status = ContentStatus.Draft,
    bool IsHighlighted = false,
    string? FrontpageSummary = null,
    IReadOnlyList<ContentAttachmentInput>? Attachments = null
);

public interface IContentService
{
    Task<List<ContentItem>> List(PortalUser user, ContentType? type, ContentStatus? status);
    Task<ContentItem?> Find(PortalUser user, ContentItemId id, ContentType? expectedType = null);
    Task<ContentItem?> GetHighlighted();
    Task<ContentItem> Create(PortalUser user, ContentCreation creation);
    Task<ContentItem> Update(PortalUser user, ContentItemId id, ContentUpdate update, ContentType? expectedType = null);
    Task<ContentItem> Update(
        PortalUser user,
        ContentItemId id,
        Func<ContentItem, ContentUpdate> update,
        ContentType expectedType
    );
    Task Delete(PortalUser user, ContentItemId id, ContentType? expectedType = null);
    Task<ContentItem> ToggleHighlight(PortalUser user, ContentItemId id, ContentType expectedType);
    Task<ContentItem> ToggleReleaseNoteStatus(PortalUser user, ContentItemId id);
}
