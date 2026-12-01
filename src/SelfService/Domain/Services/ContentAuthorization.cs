using SelfService.Domain.Models;

namespace SelfService.Domain.Services;

public class ContentAuthorization
{
    private readonly IAuthorizationService _authorization;

    public ContentAuthorization(IAuthorizationService authorization) => _authorization = authorization;

    public Task<bool> CanCreate(PortalUser user, ContentType type) =>
        type switch
        {
            ContentType.News => _authorization.CanCreateNewsItem(user),
            ContentType.Event => _authorization.CanCreateEvent(user),
            ContentType.ReleaseNote => _authorization.IsAuthorizedToCreateReleaseNotes(user),
            _ => Task.FromResult(false),
        };

    public Task<bool> CanUpdate(PortalUser user, ContentType type) =>
        type switch
        {
            ContentType.News => _authorization.CanUpdateNewsItem(user),
            ContentType.Event => _authorization.CanUpdateEvent(user),
            ContentType.ReleaseNote => _authorization.IsAuthorizedToUpdateReleaseNote(user),
            _ => Task.FromResult(false),
        };

    public Task<bool> CanDelete(PortalUser user, ContentType type) =>
        type switch
        {
            ContentType.News => _authorization.CanDeleteNewsItem(user),
            ContentType.Event => _authorization.CanDeleteEvent(user),
            ContentType.ReleaseNote => _authorization.IsAuthorizedToRemoveReleaseNote(user),
            _ => Task.FromResult(false),
        };

    public Task<bool> CanToggleReleaseNoteStatus(PortalUser user) =>
        _authorization.IsAuthorizedToToggleReleaseNoteIsActive(user);

    public async Task<bool> CanReadDraft(PortalUser user, ContentType type) =>
        await CanCreate(user, type)
        || await CanUpdate(user, type)
        || await CanDelete(user, type)
        || (
            type == ContentType.ReleaseNote
            && (
                await _authorization.IsAuthorizedToToggleReleaseNoteIsActive(user)
                || await _authorization.IsAuthorizedToListDraftReleaseNotes(user)
            )
        );
}
