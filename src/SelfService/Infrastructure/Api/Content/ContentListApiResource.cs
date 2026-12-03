using System.Text.Json.Serialization;
using SelfService.Infrastructure.Api.Capabilities;

namespace SelfService.Infrastructure.Api.Content;

public record ContentListApiResource(
    ContentItemApiResource[] Items,
    [property: JsonPropertyName("_links")] ContentListApiResource.ContentListLinks Links
)
{
    public record ContentListLinks(ResourceLink Self, ResourceLink Highlighted);
}
