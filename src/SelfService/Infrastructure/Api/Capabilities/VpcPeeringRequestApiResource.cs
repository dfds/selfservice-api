using System.Text.Json.Serialization;

namespace SelfService.Infrastructure.Api.Capabilities;

public class VpcPeeringRequestApiResource
{
    public string Id { get; set; }
    public string Region { get; set; }
    public string Status { get; set; }
    public DateTime RequestedAt { get; set; }
    public string RequestedBy { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Error { get; set; }

    public VpcPeeringRequestApiResource(
        string id,
        string region,
        string status,
        DateTime requestedAt,
        string requestedBy,
        DateTime? completedAt,
        string? error
    )
    {
        Id = id;
        Region = region;
        Status = status;
        RequestedAt = requestedAt;
        RequestedBy = requestedBy;
        CompletedAt = completedAt;
        Error = error;
    }
}

public class VpcPeeringRequestListApiResource
{
    public VpcPeeringRequestApiResource[] Items { get; set; }

    /// <summary>
    /// The regions a new request can be made for, so the portal does not keep its own list.
    /// </summary>
    public string[] SupportedRegions { get; set; }

    [JsonPropertyName("_links")]
    public VpcPeeringRequestListLinks Links { get; set; }

    public class VpcPeeringRequestListLinks
    {
        public ResourceLink Self { get; set; }

        public VpcPeeringRequestListLinks(ResourceLink self)
        {
            Self = self;
        }
    }

    public VpcPeeringRequestListApiResource(
        VpcPeeringRequestApiResource[] items,
        string[] supportedRegions,
        VpcPeeringRequestListLinks links
    )
    {
        Items = items;
        SupportedRegions = supportedRegions;
        Links = links;
    }
}
