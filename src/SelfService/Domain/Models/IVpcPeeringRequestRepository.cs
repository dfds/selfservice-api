namespace SelfService.Domain.Models;

public interface IVpcPeeringRequestRepository
{
    Task Add(VpcPeeringRequest request);
    Task<VpcPeeringRequest> Get(Guid id);
    Task<List<VpcPeeringRequest>> GetBy(CapabilityId capabilityId);

    /// <summary>
    /// True when the region already has a request that is waiting or done. A failed request does not
    /// block a new one.
    /// </summary>
    Task<bool> HasActive(CapabilityId capabilityId, string region);
}
