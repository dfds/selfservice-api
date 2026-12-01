using SelfService.Domain.Models;

namespace SelfService.Domain.Services;

public record ContentCreation(
    ContentType Type,
    string Title,
    string Content,
    DateTime Date,
    ContentStatus Status = ContentStatus.Draft,
    bool IsHighlighted = false,
    string? FrontpageSummary = null,
    IReadOnlyList<ContentAttachmentInput>? Attachments = null
);
