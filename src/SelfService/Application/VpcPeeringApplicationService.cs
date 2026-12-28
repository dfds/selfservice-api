using SelfService.Domain;
using SelfService.Domain.Events;
using SelfService.Domain.Exceptions;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Application;

public class VpcPeeringApplicationService(
    IAwsAccountRepository awsAccountRepository,
    IVpcPeeringRequestRepository vpcPeeringRequestRepository,
    IAwsEC2QueriesApplicationService awsEC2QueriesApplicationService,
    IServiceScopeFactory serviceScopeFactory,
    SystemTime systemTime
) : IVpcPeeringApplicationService
{
    [TransactionalBoundary, Outboxed]
    public async Task<Guid> RequestVpcPeering(CapabilityId capabilityId, string region, UserId requestedBy)
    {
        if (!VpcPeeringRegion.IsSupported(region))
        {
            throw new UnsupportedVpcPeeringRegionException(
                $"VPC peering is only available in {string.Join(", ", VpcPeeringRegion.Supported)}"
            );
        }

        var account = await awsAccountRepository.FindBy(capabilityId);
        if (account is null || account.Status != AwsAccountStatus.Completed || account.Registration.AccountId is null)
        {
            throw new AwsAccountNotReadyException($"Capability {capabilityId} has no completed AWS account");
        }

        if (await vpcPeeringRequestRepository.HasActive(capabilityId, region))
        {
            throw new VpcPeeringAlreadyExistsException(
                $"Capability {capabilityId} already has VPC peering in {region}"
            );
        }

        // Peerings made by hand before self-service have no request, so the account itself is checked too.
        var vpcs = await awsEC2QueriesApplicationService.GetVPCsAsync(account.Registration.AccountId.ToString());
        if (vpcs.Any(x => x.Region == region))
        {
            throw new VpcPeeringAlreadyExistsException(
                $"Capability {capabilityId} already has VPC peering in {region}"
            );
        }

        var request = VpcPeeringRequest.RequestNew(account, region, systemTime.Now, requestedBy);
        await vpcPeeringRequestRepository.Add(request);

        return request.Id;
    }

    public async Task PublishVpcPeeringToGit(VpcPeeringRequested vpcPeeringRequested)
    {
        var request = await vpcPeeringRequestRepository.Get(Guid.Parse(vpcPeeringRequested.RequestId!));
        if (request.Status != VpcPeeringRequestStatus.Requested)
        {
            return;
        }

        // The real repository clones aws-account-manifests when it is created, so it is only resolved here.
        using var scope = serviceScopeFactory.CreateScope();
        var manifestRepository = scope.ServiceProvider.GetRequiredService<IAwsAccountManifestRepository>();
        await manifestRepository.AddVpcPeering(request.AwsAccountId, request.CapabilityId, request.Region);
    }
}
