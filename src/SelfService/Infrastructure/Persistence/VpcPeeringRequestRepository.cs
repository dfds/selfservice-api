using Microsoft.EntityFrameworkCore;
using SelfService.Domain.Exceptions;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Persistence;

public class VpcPeeringRequestRepository(SelfServiceDbContext dbContext) : IVpcPeeringRequestRepository
{
    public async Task Add(VpcPeeringRequest request)
    {
        await dbContext.VpcPeeringRequests.AddAsync(request);
    }

    public async Task<VpcPeeringRequest> Get(Guid id)
    {
        var request = await dbContext.VpcPeeringRequests.FindAsync(id);
        if (request is null)
        {
            throw EntityNotFoundException<VpcPeeringRequest>.UsingId(id.ToString());
        }

        return request;
    }

    public Task<List<VpcPeeringRequest>> GetBy(CapabilityId capabilityId) =>
        dbContext
            .VpcPeeringRequests.Where(x => x.CapabilityId == capabilityId)
            .OrderByDescending(x => x.RequestedAt)
            .ToListAsync();

    public Task<bool> HasActive(CapabilityId capabilityId, string region) =>
        dbContext.VpcPeeringRequests.AnyAsync(x =>
            x.CapabilityId == capabilityId && x.Region == region && x.Status != VpcPeeringRequestStatus.Failed
        );
}
