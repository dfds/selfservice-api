namespace SelfService.Domain.Models;

public interface IContentRepository
{
    Task<ContentItem?> Find(ContentItemId id);
    Task<List<ContentItem>> List(ContentType? type, ContentStatus? status, IReadOnlyCollection<ContentType> draftTypes);
    Task<ContentItem?> GetHighlighted();
    Task Add(ContentItem item);
    Task Remove(ContentItem item);
    Task LockMutations();
    Task ClearOtherHighlights(ContentItemId exceptId, string actor, DateTime now);
}
