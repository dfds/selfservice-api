using SelfService.Domain.Events;

namespace SelfService.Domain.Models;

public enum VpcPeeringRequestStatus
{
    Requested,
    Completed,
    Failed,
}

public static class VpcPeeringRegion
{
    // Mirrors the deploy_vpc_peering_<region> inputs that org-account-context in aws-account-manifests supports.
    public static readonly IReadOnlyList<string> Supported = ["eu-west-1", "eu-central-1"];

    public static bool IsSupported(string? region) => region is not null && Supported.Contains(region);
}

/// <summary>
/// A request for a peering VPC in one region of a capability's AWS account. The peering itself is
/// created by aws-account-manifests, so the request only tracks what was asked for and how it ended.
/// </summary>
public class VpcPeeringRequest : AggregateRoot<Guid>
{
    public VpcPeeringRequest(
        Guid id,
        CapabilityId capabilityId,
        AwsAccountId awsAccountId,
        string region,
        DateTime requestedAt,
        string requestedBy,
        VpcPeeringRequestStatus status = VpcPeeringRequestStatus.Requested,
        DateTime? completedAt = null,
        string? error = null
    )
        : base(id)
    {
        CapabilityId = capabilityId;
        AwsAccountId = awsAccountId;
        Region = region;
        RequestedAt = requestedAt;
        RequestedBy = requestedBy;
        Status = status;
        CompletedAt = completedAt;
        Error = error;
    }

    public CapabilityId CapabilityId { get; private set; }
    public AwsAccountId AwsAccountId { get; private set; }
    public string Region { get; private set; }
    public DateTime RequestedAt { get; private set; }
    public string RequestedBy { get; private set; }
    public VpcPeeringRequestStatus Status { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public string? Error { get; private set; }

    public static VpcPeeringRequest RequestNew(
        AwsAccount account,
        string region,
        DateTime requestedAt,
        string requestedBy
    )
    {
        var request = new VpcPeeringRequest(
            id: Guid.NewGuid(),
            capabilityId: account.CapabilityId,
            awsAccountId: account.Id,
            region: region,
            requestedAt: requestedAt,
            requestedBy: requestedBy
        );

        request.Raise(new VpcPeeringRequested { RequestId = request.Id.ToString() });

        return request;
    }
}
