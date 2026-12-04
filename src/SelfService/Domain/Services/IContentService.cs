using SelfService.Domain.Models;

namespace SelfService.Domain.Services;

public interface IContentService
{
    Task<List<ContentItem>> List(PortalUser user, ContentType? type, ContentStatus? status);
    Task<ContentItem?> Find(PortalUser user, ContentItemId id);
    Task<ContentItem?> GetHighlighted();
    Task<ContentItem> Create(PortalUser user, ContentCreation creation);
    Task<ContentItem> Update(PortalUser user, ContentItemId id, ContentUpdate update);
    Task Delete(PortalUser user, ContentItemId id);
}
