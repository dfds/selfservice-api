using SelfService.Domain.Models;

namespace SelfService.Domain.Services;

public class ContentService : IContentService
{
    private readonly IContentRepository _repository;
    private readonly ContentAuthorization _authorization;
    private readonly SystemTime _clock;

    public ContentService(IContentRepository repository, ContentAuthorization authorization, SystemTime clock)
    {
        _repository = repository;
        _authorization = authorization;
        _clock = clock;
    }

    public async Task<List<ContentItem>> List(PortalUser user, ContentType? type, ContentStatus? status)
    {
        var draftTypes = new List<ContentType>();
        foreach (var candidate in Enum.GetValues<ContentType>())
            if (await _authorization.CanReadDraft(user, candidate))
                draftTypes.Add(candidate);
        return await _repository.List(type, status, draftTypes);
    }

    public async Task<ContentItem?> Find(PortalUser user, ContentItemId id)
    {
        var item = await _repository.Find(id);
        if (item == null || (item.Status == ContentStatus.Draft && !await _authorization.CanReadDraft(user, item.Type)))
            return null;
        return item;
    }

    public Task<ContentItem?> GetHighlighted() => _repository.GetHighlighted();

    [TransactionalBoundary]
    public async Task<ContentItem> Update(PortalUser user, ContentItemId id, ContentUpdate update)
    {
        var item = await FindRequired(id);
        if (!await _authorization.CanUpdate(user, item.Type))
            throw new UnauthorizedAccessException();
        var now = _clock.Now;
        item.Update(update, user.Id.ToString(), now);
        if (item.IsHighlighted)
            await _repository.ClearOtherHighlights(item.Id, user.Id.ToString(), now);
        return item;
    }

    [TransactionalBoundary]
    public async Task Delete(PortalUser user, ContentItemId id)
    {
        var item = await FindRequired(id);
        if (!await _authorization.CanDelete(user, item.Type))
            throw new UnauthorizedAccessException();
        await _repository.Remove(item);
    }

    private async Task<ContentItem> FindRequired(ContentItemId id) =>
        await _repository.Find(id) ?? throw new KeyNotFoundException();

    [TransactionalBoundary]
    public async Task<ContentItem> Create(PortalUser user, ContentCreation creation)
    {
        if (!await _authorization.CanCreate(user, creation.Type))
            throw new UnauthorizedAccessException();
        var now = _clock.Now;
        var item = ContentItem.Create(
            creation.Type,
            creation.Title,
            creation.Content,
            creation.Date,
            user.Id.ToString(),
            now,
            creation.Status,
            creation.IsHighlighted,
            creation.FrontpageSummary,
            creation.Attachments
        );
        if (item.IsHighlighted)
            await _repository.ClearOtherHighlights(item.Id, user.Id.ToString(), now);
        await _repository.Add(item);
        return item;
    }
}
