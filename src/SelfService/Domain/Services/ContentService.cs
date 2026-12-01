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

    public async Task<ContentItem?> Find(PortalUser user, ContentItemId id, ContentType? expectedType = null)
    {
        var item = await _repository.Find(id);
        if (
            item == null
            || (expectedType.HasValue && item.Type != expectedType.Value)
            || (item.Status == ContentStatus.Draft && !await _authorization.CanReadDraft(user, item.Type))
        )
            return null;
        return item;
    }

    public Task<ContentItem?> GetHighlighted() => _repository.GetHighlighted();

    [TransactionalBoundary]
    public async Task<ContentItem> Update(
        PortalUser user,
        ContentItemId id,
        ContentUpdate update,
        ContentType? expectedType = null
    ) => await Mutate(user, id, expectedType, _ => update, type => _authorization.CanUpdate(user, type));

    [TransactionalBoundary]
    public async Task<ContentItem> Update(
        PortalUser user,
        ContentItemId id,
        Func<ContentItem, ContentUpdate> update,
        ContentType expectedType
    ) => await Mutate(user, id, expectedType, update, type => _authorization.CanUpdate(user, type));

    [TransactionalBoundary]
    public async Task<ContentItem> ToggleHighlight(PortalUser user, ContentItemId id, ContentType expectedType) =>
        await Mutate(
            user,
            id,
            expectedType,
            item => new ContentUpdate { IsHighlighted = !item.IsHighlighted },
            type => _authorization.CanUpdate(user, type)
        );

    [TransactionalBoundary]
    public async Task<ContentItem> ToggleReleaseNoteStatus(PortalUser user, ContentItemId id) =>
        await Mutate(
            user,
            id,
            ContentType.ReleaseNote,
            item => new ContentUpdate
            {
                Status = item.Status == ContentStatus.Published ? ContentStatus.Draft : ContentStatus.Published,
            },
            _ => _authorization.CanToggleReleaseNoteStatus(user)
        );

    private async Task<ContentItem> Mutate(
        PortalUser user,
        ContentItemId id,
        ContentType? expectedType,
        Func<ContentItem, ContentUpdate> update,
        Func<ContentType, Task<bool>> authorize
    )
    {
        await _repository.LockMutations();
        var item = await FindExpectedType(id, expectedType);
        if (!await authorize(item.Type))
            throw new UnauthorizedAccessException();
        var now = _clock.Now;
        item.Update(update(item), user.Id.ToString(), now);
        if (item.IsHighlighted)
            await _repository.ClearOtherHighlights(item.Id, user.Id.ToString(), now);
        return item;
    }

    [TransactionalBoundary]
    public async Task Delete(PortalUser user, ContentItemId id, ContentType? expectedType = null)
    {
        await _repository.LockMutations();
        var item = await FindExpectedType(id, expectedType);
        if (!await _authorization.CanDelete(user, item.Type))
            throw new UnauthorizedAccessException();
        await _repository.Remove(item);
    }

    private async Task<ContentItem> FindExpectedType(ContentItemId id, ContentType? expectedType)
    {
        var item = await _repository.Find(id);
        if (item == null || (expectedType.HasValue && item.Type != expectedType.Value))
            throw new KeyNotFoundException();
        return item;
    }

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
        await _repository.LockMutations();
        if (item.IsHighlighted)
            await _repository.ClearOtherHighlights(item.Id, user.Id.ToString(), now);
        await _repository.Add(item);
        return item;
    }
}
