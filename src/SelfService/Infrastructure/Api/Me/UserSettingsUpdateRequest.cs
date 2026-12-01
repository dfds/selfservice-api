using System.ComponentModel.DataAnnotations;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Api.Me;

// Compatibility belongs to HTTP input, not the persisted UserSettings model.
public class UserSettingsUpdateRequest : IValidatableObject
{
    private bool? _signedUpForEvents;
    private bool? _signedUpForDemos;
    private bool _hasEvents;
    private bool _hasDemos;

    public bool? SignedUpForEvents
    {
        get => _signedUpForEvents;
        set
        {
            _hasEvents = true;
            _signedUpForEvents = value;
        }
    }
    public bool? SignedUpForDemos
    {
        get => _signedUpForDemos;
        set
        {
            _hasDemos = true;
            _signedUpForDemos = value;
        }
    }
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

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if ((_hasEvents && !SignedUpForEvents.HasValue) || (_hasDemos && !SignedUpForDemos.HasValue))
            yield return new ValidationResult("A supplied signup preference must be a boolean.");
        if (SignedUpForEvents.HasValue && SignedUpForDemos.HasValue && SignedUpForEvents != SignedUpForDemos)
            yield return new ValidationResult("Signup preference aliases must agree when both are supplied.");
    }

    public UserSettings ToDomain() =>
        new()
        {
            SignedUpForEvents = SignedUpForEvents ?? SignedUpForDemos ?? false,
            ShowOnlyMyCapabilities = ShowOnlyMyCapabilities,
            ShowDeletedCapabilities = ShowDeletedCapabilities,
            SeenWhatsNewIds = SeenWhatsNewIds,
            DismissedWhatsNewIds = DismissedWhatsNewIds,
            CompletedWhatsNewIds = CompletedWhatsNewIds,
            SeenReleaseNoteIds = SeenReleaseNoteIds,
        };
}
