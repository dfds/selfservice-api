using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Content;

namespace SelfService.Infrastructure.Api.ReleaseNotes;

public class LegacyReleaseNoteAdapter
{
    private readonly IContentService _content;

    public LegacyReleaseNoteAdapter(IContentService content) => _content = content;

    public async Task<IEnumerable<ReleaseNote>> List(PortalUser user) =>
        (await _content.List(user, ContentType.ReleaseNote, null))
            .Select(LegacyContentProjection.ReleaseNote)
            .ToArray();

    public async Task<ReleaseNote> Find(PortalUser user, ReleaseNoteId id) =>
        LegacyContentProjection.ReleaseNote(
            await _content.Find(user, ContentItemId.Parse(id.ToString()), ContentType.ReleaseNote)
                ?? throw new KeyNotFoundException()
        );

    public async Task<ReleaseNote> Create(PortalUser user, NewReleaseNotesRequest request) =>
        LegacyContentProjection.ReleaseNote(
            await _content.Create(
                user,
                new ContentCreation(
                    ContentType.ReleaseNote,
                    request.Title!.Trim(),
                    request.Content!,
                    request.ReleaseDate,
                    request.IsActive ? ContentStatus.Published : ContentStatus.Draft
                )
            )
        );

    public async Task Update(PortalUser user, ReleaseNoteId id, NewReleaseNotesRequest request) =>
        await _content.Update(
            user,
            ContentItemId.Parse(id.ToString()),
            new ContentUpdate
            {
                Title = request.Title!.Trim(),
                Content = request.Content!,
                Date = request.ReleaseDate,
            },
            ContentType.ReleaseNote
        );

    public async Task ToggleActive(PortalUser user, ReleaseNoteId id) =>
        await _content.ToggleReleaseNoteStatus(user, ContentItemId.Parse(id.ToString()));

    public Task Delete(PortalUser user, ReleaseNoteId id) =>
        _content.Delete(user, ContentItemId.Parse(id.ToString()), ContentType.ReleaseNote);
}
