using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Persistence;

public interface IAwsAccountManifestRepository
{
    public HashSet<String> GetAll();
    public Task Add(AwsAccountManifest manifest);

    /// <summary>
    /// Adds the peering block for the region to the account's terragrunt.hcl and pushes it. Does nothing
    /// when the block is already there.
    /// </summary>
    public Task AddVpcPeering(AwsAccountId awsAccountId, CapabilityId capabilityId, string region);
}
