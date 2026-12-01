using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SelfService.Domain.Models;
using SelfService.Domain.Services;

namespace SelfService.Infrastructure.Api.Content;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class ContentCreateRequest : IValidatableObject
{
    [Required, EnumDataType(typeof(ContentType))]
    public ContentType? Type { get; set; }

    [Required]
    public string? Title { get; set; }

    [Required]
    public string? Content { get; set; }

    [Required]
    public DateTime? Date { get; set; }

    [EnumDataType(typeof(ContentStatus))]
    public ContentStatus Status { get; set; } = ContentStatus.Draft;
    public bool IsHighlighted { get; set; }
    public string? FrontpageSummary { get; set; }
    public List<ContentAttachmentRequest>? Attachments { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Date.HasValue && (Date.Value == default || Date.Value.Kind == DateTimeKind.Unspecified))
            yield return new ValidationResult(
                "Date must be an ISO 8601 instant with a UTC offset.",
                new[] { nameof(Date) }
            );
        if (Attachments?.Any(x => x == null) == true)
            yield return new ValidationResult(
                "Attachments must not contain null entries.",
                new[] { nameof(Attachments) }
            );
    }

    public ContentCreation ToDomain() =>
        new(
            Type!.Value,
            Title!,
            Content!,
            Date!.Value,
            Status,
            IsHighlighted,
            FrontpageSummary,
            Attachments?.Select(x => x.ToDomain()).ToArray()
        );
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class ContentAttachmentRequest
{
    public Guid? Id { get; set; }

    [Required]
    public string? Url { get; set; }

    [Required, EnumDataType(typeof(ContentAttachmentType))]
    public ContentAttachmentType? Type { get; set; }
    public string? Description { get; set; }

    public ContentAttachmentInput ToDomain() => new(Id, Url!, Type!.Value, Description);
}
