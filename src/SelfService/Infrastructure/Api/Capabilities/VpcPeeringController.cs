using Microsoft.AspNetCore.Mvc;
using SelfService.Application;
using SelfService.Domain.Exceptions;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.RBAC;

namespace SelfService.Infrastructure.Api.Capabilities;

[Route("capabilities")]
[Produces("application/json")]
[RbacConfig(nameof(RbacObjectType.Capability), "id")]
[ApiController]
public class VpcPeeringController(
    ICapabilityRepository capabilityRepository,
    IVpcPeeringRequestRepository vpcPeeringRequestRepository,
    IVpcPeeringApplicationService vpcPeeringApplicationService,
    IAuthorizationService authorizationService,
    ApiResourceFactory apiResourceFactory
) : ControllerBase
{
    [HttpGet("{id:required}/awsaccount/vpc-peerings")]
    [ProducesResponseType(typeof(VpcPeeringRequestListApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [RequiresPermission("aws", "read")]
    public async Task<IActionResult> GetVpcPeeringRequests(string id)
    {
        if (!User.TryGetUserId(out var userId))
            return Unauthorized();

        if (!CapabilityId.TryParse(id, out var capabilityId) || !await capabilityRepository.Exists(capabilityId))
            return NotFound();

        if (!await authorizationService.CanViewAwsAccount(userId, capabilityId))
            return Unauthorized();

        var requests = await vpcPeeringRequestRepository.GetBy(capabilityId);
        return Ok(await apiResourceFactory.Convert(capabilityId, requests));
    }

    [HttpPost("{id:required}/awsaccount/vpc-peerings")]
    [ProducesResponseType(typeof(VpcPeeringRequestApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [RequiresPermission("aws", "create")]
    public async Task<IActionResult> RequestVpcPeering(string id, [FromBody] NewVpcPeeringRequest request)
    {
        if (!User.TryGetUserId(out var userId))
            return Unauthorized();

        if (!CapabilityId.TryParse(id, out var capabilityId) || !await capabilityRepository.Exists(capabilityId))
            return NotFound();

        if (!await authorizationService.CanRequestVpcPeering(userId, capabilityId))
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(request.region))
            return ProblemResult("A region is required", StatusCodes.Status400BadRequest, "Missing region");

        try
        {
            var requestId = await vpcPeeringApplicationService.RequestVpcPeering(capabilityId, request.region, userId);
            return Ok(apiResourceFactory.Convert(await vpcPeeringRequestRepository.Get(requestId)));
        }
        catch (UnsupportedVpcPeeringRegionException e)
        {
            return ProblemResult(e.Message, StatusCodes.Status400BadRequest, "Unsupported region");
        }
        catch (AwsAccountNotReadyException e)
        {
            return ProblemResult(e.Message, StatusCodes.Status409Conflict, "AWS account not ready");
        }
        catch (VpcPeeringAlreadyExistsException e)
        {
            return ProblemResult(e.Message, StatusCodes.Status409Conflict, "VPC peering already exists");
        }
    }

    private ObjectResult ProblemResult(string detail, int status, string title) =>
        StatusCode(
            status,
            new ProblemDetails
            {
                Title = title,
                Detail = detail,
                Status = status,
            }
        );
}
