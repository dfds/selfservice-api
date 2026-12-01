using System.Text.Json.Serialization;
using SelfService.Infrastructure.Api.Capabilities;

namespace SelfService.Infrastructure.Api.Events;

public record EventSignupApiResource(string Email, string Name);

public class EventSignupsApiResponse
{
    public EventSignupApiResource[] Items { get; set; } = Array.Empty<EventSignupApiResource>();

    [JsonPropertyName("_links")]
    public required EventSignupsLinks Links { get; set; }

    public class EventSignupsLinks
    {
        public ResourceLink? Self { get; set; }
    }
}
