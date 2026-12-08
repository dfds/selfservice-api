namespace SelfService.Domain.Models;

public class ContentItem : Entity<ContentItemId>
{
    public ContentType Type { get; private set; }
    public string Title { get; private set; } = "";
    public string Content { get; private set; } = "";
    public DateTime Date { get; private set; }
    public ContentStatus Status { get; private set; }
    public string? FrontpageSummary { get; private set; }
    public bool IsHighlighted { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = "";
    public DateTime ModifiedAt { get; private set; }
    public string ModifiedBy { get; private set; } = "";
    public string EffectiveFrontpageSummary => string.IsNullOrWhiteSpace(FrontpageSummary) ? Content : FrontpageSummary;

    private readonly List<ContentAttachment> _attachments = new();
    public IReadOnlyCollection<ContentAttachment> Attachments => _attachments.AsReadOnly();

    private ContentItem() { }

    private ContentItem(ContentItemId id)
        : base(id) { }

    public static ContentItem Create(
        ContentType type,
        string title,
        string content,
        DateTime date,
        string actor,
        DateTime now,
        ContentStatus status = ContentStatus.Draft,
        bool isHighlighted = false,
        string? frontpageSummary = null,
        IReadOnlyList<ContentAttachmentInput>? attachments = null,
        ContentItemId? id = null
    )
    {
        if (!Enum.IsDefined(type))
            throw new ArgumentException("Unknown content type.");
        Validate(title, content, date, status, isHighlighted, actor);
        var item = new ContentItem(id ?? ContentItemId.New())
        {
            Type = type,
            Title = title,
            Content = content,
            Date = ToUtc(date),
            Status = status,
            FrontpageSummary = frontpageSummary,
            IsHighlighted = isHighlighted,
            CreatedAt = ToUtc(now),
            CreatedBy = actor,
            ModifiedAt = ToUtc(now),
            ModifiedBy = actor,
        };
        if (attachments != null)
        {
            item.ValidateAttachments(attachments);
            item.ReplaceAttachments(attachments, ToUtc(now));
        }
        return item;
    }

    public void Update(ContentUpdate update, string actor, DateTime now)
    {
        var title = update.Title ?? Title;
        var content = update.Content ?? Content;
        var date = update.Date ?? Date;
        var status = update.Status ?? Status;
        var highlighted = update.IsHighlighted ?? IsHighlighted;
        if (status == ContentStatus.Draft && update.IsHighlighted != true)
            highlighted = false;
        Validate(title, content, date, status, highlighted, actor);
        if (update.Attachments != null)
            ValidateAttachments(update.Attachments);
        Title = title;
        Content = content;
        Date = ToUtc(date);
        Status = status;
        IsHighlighted = highlighted;
        if (update.ReplaceFrontpageSummary)
            FrontpageSummary = update.FrontpageSummary;
        if (update.Attachments != null)
            ReplaceAttachments(update.Attachments, ToUtc(now));
        ModifiedBy = actor;
        ModifiedAt = ToUtc(now);
    }

    public void ClearHighlight(string actor, DateTime now) =>
        Update(new ContentUpdate { IsHighlighted = false }, actor, now);

    private static void Validate(
        string title,
        string content,
        DateTime date,
        ContentStatus status,
        bool highlighted,
        string actor
    )
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Title and content must not be blank.");
        if (date == default)
            throw new ArgumentException("Date is required.");
        if (!Enum.IsDefined(status))
            throw new ArgumentException("Unknown content status.");
        if (highlighted && status != ContentStatus.Published)
            throw new ArgumentException("Only published content can be highlighted.");
        if (string.IsNullOrWhiteSpace(actor))
            throw new ArgumentException("An actor is required.");
    }

    private void ValidateAttachments(IReadOnlyList<ContentAttachmentInput> attachments)
    {
        var ids = new HashSet<Guid>();
        foreach (var attachment in attachments)
        {
            if (
                attachment == null
                || !Enum.IsDefined(attachment.Type)
                || !Uri.TryCreate(attachment.Url, UriKind.Absolute, out var url)
                || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
            )
                throw new ArgumentException("Attachments require a valid type and an absolute HTTP(S) URL.");
            if (
                attachment.Id.HasValue
                && (!ids.Add(attachment.Id.Value) || !_attachments.Any(a => a.Id == attachment.Id.Value))
            )
                throw new ArgumentException("Attachment IDs must be unique and belong to this content item.");
        }
    }

    private void ReplaceAttachments(IReadOnlyList<ContentAttachmentInput> attachments, DateTime now)
    {
        var retained = attachments.Where(a => a.Id.HasValue).Select(a => a.Id!.Value).ToHashSet();
        _attachments.RemoveAll(a => !retained.Contains(a.Id));
        foreach (var input in attachments)
        {
            if (input.Id.HasValue)
                _attachments.Single(a => a.Id == input.Id.Value).Update(input);
            else
                _attachments.Add(new ContentAttachment(Id, input, now));
        }
    }

    private static DateTime ToUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : value.ToUniversalTime();
}
