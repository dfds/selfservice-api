using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Api.Me;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class UserSettingsUpdateRequest
{
    public bool SignedUpForEvents { get; set; }
    public bool ShowOnlyMyCapabilities { get; set; }
    public bool ShowDeletedCapabilities { get; set; }

    [Required]
    public List<string> SeenWhatsNewIds { get; set; } = new();

    [Required]
    public List<string> DismissedWhatsNewIds { get; set; } = new();

    [Required]
    public List<string> CompletedWhatsNewIds { get; set; } = new();

    [Required]
    public List<string> SeenReleaseNoteIds { get; set; } = new();

    public UserSettings ToDomain() =>
        new()
        {
            SignedUpForEvents = SignedUpForEvents,
            ShowOnlyMyCapabilities = ShowOnlyMyCapabilities,
            ShowDeletedCapabilities = ShowDeletedCapabilities,
            SeenWhatsNewIds = SeenWhatsNewIds,
            DismissedWhatsNewIds = DismissedWhatsNewIds,
            CompletedWhatsNewIds = CompletedWhatsNewIds,
            SeenReleaseNoteIds = SeenReleaseNoteIds,
        };
}
