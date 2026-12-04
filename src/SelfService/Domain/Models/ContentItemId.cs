namespace SelfService.Domain.Models;

public class ContentItemId : ValueObjectGuid<ContentItemId>
{
    private ContentItemId(Guid value)
        : base(value) { }
}
