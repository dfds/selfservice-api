using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Api.Content;

public record ContentAttachmentApiResource(
    Guid Id,
    string Url,
    ContentAttachmentType Type,
    string? Description,
    DateTime CreatedAt
);
