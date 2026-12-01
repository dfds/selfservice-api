using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Api.Content;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class ContentUpdateRequest : IValidatableObject
{
    private readonly HashSet<string> _provided = new();
    private string? _title;
    private string? _content;
    private DateTime? _date;
    private ContentStatus? _status;
    private bool? _isHighlighted;
    private string? _frontpageSummary;
    private List<ContentAttachmentRequest>? _attachments;

    // Presence tracking distinguishes omission (preserve) from explicit null (clear or reject).
    public string? Title
    {
        get => _title;
        set
        {
            _provided.Add(nameof(Title));
            _title = value;
        }
    }
    public string? Content
    {
        get => _content;
        set
        {
            _provided.Add(nameof(Content));
            _content = value;
        }
    }
    public DateTime? Date
    {
        get => _date;
        set
        {
            _provided.Add(nameof(Date));
            _date = value;
        }
    }

    public ContentStatus? Status
    {
        get => _status;
        set
        {
            _provided.Add(nameof(Status));
            _status = value;
        }
    }
    public bool? IsHighlighted
    {
        get => _isHighlighted;
        set
        {
            _provided.Add(nameof(IsHighlighted));
            _isHighlighted = value;
        }
    }
    public string? FrontpageSummary
    {
        get => _frontpageSummary;
        set
        {
            _provided.Add(nameof(FrontpageSummary));
            _frontpageSummary = value;
        }
    }
    public List<ContentAttachmentRequest>? Attachments
    {
        get => _attachments;
        set
        {
            _provided.Add(nameof(Attachments));
            _attachments = value;
        }
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var nullFields = new[]
        {
            (nameof(Title), Title == null),
            (nameof(Content), Content == null),
            (nameof(Date), Date == null),
            (nameof(Status), Status == null),
            (nameof(IsHighlighted), IsHighlighted == null),
            (nameof(Attachments), Attachments == null),
        };
        foreach (var (field, missing) in nullFields)
            if (_provided.Contains(field) && missing)
                yield return new ValidationResult($"{field} must not be null when supplied.", new[] { field });
        if (Date.HasValue && (Date.Value == default || Date.Value.Kind == DateTimeKind.Unspecified))
            yield return new ValidationResult(
                "Date must be an ISO 8601 instant with a UTC offset.",
                new[] { nameof(Date) }
            );
        if (Status.HasValue && !Enum.IsDefined(Status.Value))
            yield return new ValidationResult("Unknown content status.", new[] { nameof(Status) });
        if (Attachments?.Any(x => x == null) == true)
            yield return new ValidationResult(
                "Attachments must not contain null entries.",
                new[] { nameof(Attachments) }
            );
    }

    public ContentUpdate ToDomain() =>
        new()
        {
            Title = Title,
            Content = Content,
            Date = Date,
            Status = Status,
            IsHighlighted = IsHighlighted,
            FrontpageSummary = FrontpageSummary,
            ReplaceFrontpageSummary = _provided.Contains(nameof(FrontpageSummary)),
            Attachments = Attachments?.Select(x => x.ToDomain()).ToArray(),
        };
}
