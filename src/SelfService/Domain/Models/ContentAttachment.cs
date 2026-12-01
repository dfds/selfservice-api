namespace SelfService.Domain.Models;

public enum ContentAttachmentType
{
    Document,
    Recording,
    Image,
    Other,
}

public record ContentAttachmentInput(Guid? Id, string Url, ContentAttachmentType Type, string? Description);

public class ContentAttachment : Entity<Guid>
{
    public ContentItemId ContentItemId { get; private set; } = default!;
    public string Url { get; private set; } = "";
    public ContentAttachmentType AttachmentType { get; private set; }
    public string? Description { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private ContentAttachment() { }

    internal ContentAttachment(ContentItemId parentId, ContentAttachmentInput input, DateTime now)
        : base(Guid.NewGuid())
    {
        ContentItemId = parentId;
        CreatedAt = now;
        Update(input);
    }

    internal void Update(ContentAttachmentInput input)
    {
        Url = input.Url;
        AttachmentType = input.Type;
        Description = input.Description;
    }
}
