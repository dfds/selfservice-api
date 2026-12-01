using Microsoft.AspNetCore.Mvc;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Capabilities;

namespace SelfService.Infrastructure.Api.Events;

[Route("events")]
[Produces("application/json")]
[ApiController]
public class EventController : ControllerBase
{
    private readonly ApiResourceFactory _resources;
    private readonly IEventSignupService _signups;
    private readonly IAuthorizationService _authorization;

    public EventController(
        ApiResourceFactory resources,
        IEventSignupService signups,
        IAuthorizationService authorization
    )
    {
        _resources = resources;
        _signups = signups;
        _authorization = authorization;
    }

    [HttpGet("signups")]
    [ProducesResponseType(typeof(EventSignupsApiResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetActiveSignups()
    {
        if (!User.TryGetUserId(out _))
            return Unauthorized(
                new ProblemDetails { Title = "Unauthorized", Detail = "You are not authorized to perform this action" }
            );
        if (!await _authorization.CanSynchronizeAwsECRAndDatabaseECR(User.ToPortalUser()))
            return Unauthorized();
        return Ok(_resources.Convert(await _signups.GetActiveSignups()));
    }
}
