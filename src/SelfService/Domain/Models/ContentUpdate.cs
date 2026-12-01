namespace SelfService.Domain.Models;

public record ContentUpdate
{
    public string? Title { get; init; }
    public string? Content { get; init; }
    public DateTime? Date { get; init; }
    public ContentStatus? Status { get; init; }
    public bool? IsHighlighted { get; init; }
    public bool ReplaceFrontpageSummary { get; init; }
    public string? FrontpageSummary { get; init; }
    public IReadOnlyList<ContentAttachmentInput>? Attachments { get; init; }
}
