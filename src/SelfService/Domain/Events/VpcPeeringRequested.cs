using SelfService.Domain.Models;

namespace SelfService.Domain.Events;

public class VpcPeeringRequested : IDomainEvent
{
    public const string EventType = "vpc-peering-requested";

    public string? RequestId { get; set; }
}
