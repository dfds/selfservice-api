using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Api.Content;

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
