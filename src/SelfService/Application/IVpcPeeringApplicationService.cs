using SelfService.Domain.Events;
using SelfService.Domain.Models;

namespace SelfService.Application;

public interface IVpcPeeringApplicationService
{
    Task<Guid> RequestVpcPeering(CapabilityId capabilityId, string region, UserId requestedBy);
    Task PublishVpcPeeringToGit(VpcPeeringRequested vpcPeeringRequested);
}
