using Microsoft.AspNetCore.Mvc;
using SelfService.Infrastructure.Api.Capabilities;
using SelfService.Domain.Services;

namespace SelfService.Infrastructure.Api.Demos;

// Only the frontend-used signup contract remains. Recording CRUD has been retired.
[Route("demos")]
[Produces("application/json")]
[ApiController]
public class DemoRecordingController : ControllerBase
{
    private readonly ApiResourceFactory _apiResourceFactory;
    private readonly IDemoApplicationService _demoApplicationService;
    private readonly IAuthorizationService _authorizationService;

    public DemoRecordingController(
        ApiResourceFactory apiResourceFactory,
        IDemoApplicationService demoApplicationService,
        IAuthorizationService authorizationService
    )
    {
        _apiResourceFactory = apiResourceFactory;
        _demoApplicationService = demoApplicationService;
        _authorizationService = authorizationService;
    }

    [HttpGet("signups")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> GetActiveSignups()
    {
        if (!User.TryGetUserId(out var principalId))
            return Unauthorized(new ProblemDetails
            {
                Title = "Unauthorized", Detail = "You are not authorized to perform this action"
            });
        if (!await _authorizationService.CanSynchronizeAwsECRAndDatabaseECR(User.ToPortalUser()))
            return Unauthorized();
        return Ok(_apiResourceFactory.Convert(await _demoApplicationService.GetActiveSignups()));
    }
}
