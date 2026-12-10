using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using SelfService.Application;
using SelfService.Infrastructure.Api.RBAC;
using SelfService.Infrastructure.OnePassword;
using Swashbuckle.AspNetCore.Annotations;

namespace SelfService.Infrastructure.Api.OnePassword;

[Route("me/onepassword")]
[RbacConfig(nameof(RbacObjectType.Global), "id")]
[Produces("application/json")]
[ApiController]
[SwaggerTag(
    "Self-service recovery of 1Password account. The account is found "
        + "by the caller's DFDS addresses from the token, never from the request"
)]
public class OnePasswordController : ControllerBase
{
    private readonly IOnePasswordRecoveryApplicationService _service;
    private readonly OnePasswordApiResourceFactory _apiResourceFactory;
    private readonly OpMgmtConfig _config;

    public OnePasswordController(
        IOnePasswordRecoveryApplicationService service,
        OnePasswordApiResourceFactory apiResourceFactory,
        OpMgmtConfig config
    )
    {
        _service = service;
        _apiResourceFactory = apiResourceFactory;
        _config = config;
    }

    [HttpGet("")]
    [RequiresPermission("onepassword", "recover-own")]
    [SwaggerOperation(Summary = "Get 1Password account and recovery status", OperationId = "OnePasswordGetMe")]
    [SwaggerResponse(StatusCodes.Status200OK, "The caller's account.", typeof(OnePasswordApiResource))]
    [SwaggerResponse(StatusCodes.Status403Forbidden, "Plain text: Missing permission recover-own.")]
    [SwaggerResponse(StatusCodes.Status404NotFound, "SS_OPMGMT_ENDPOINT is unset. Empty body.")]
    public async Task<IActionResult> GetMe(CancellationToken cancellationToken)
    {
        if (!_config.Enabled)
        {
            return NotFound();
        }

        var view = await _service.GetOwn(User, cancellationToken);
        return Ok(_apiResourceFactory.Convert(view));
    }

    [HttpPost("recovery")]
    [RequiresPermission("onepassword", "recover-own")]
    [SwaggerOperation(Summary = "Begin recovery of 1Password account", OperationId = "OnePasswordBeginRecovery")]
    [SwaggerResponse(
        StatusCodes.Status202Accepted,
        "Recovery begun or requested. If lastRequest.confirmed is false, the portal cannot finish it automatically.",
        typeof(OnePasswordApiResource)
    )]
    [SwaggerResponse(StatusCodes.Status403Forbidden, "Plain text: Missing permission recover-own.")]
    [SwaggerResponse(StatusCodes.Status404NotFound, "SS_OPMGMT_ENDPOINT is unset. Empty body.")]
    [SwaggerResponse(
        StatusCodes.Status409Conflict,
        "The caller is not eligible; reason says why.",
        typeof(ProblemDetails),
        "application/json"
    )]
    [SwaggerResponse(
        StatusCodes.Status429TooManyRequests,
        "The recovery limit was reached. The reason is cap and Retry-After gives the estimated wait in seconds when available.",
        typeof(ProblemDetails),
        "application/json"
    )]
    [SwaggerResponse(
        StatusCodes.Status502BadGateway,
        "op-mgmt failed to start the recovery.",
        typeof(ProblemDetails),
        "application/json"
    )]
    public async Task<IActionResult> BeginRecovery(CancellationToken cancellationToken)
    {
        if (!_config.Enabled)
        {
            return NotFound();
        }

        var result = await _service.BeginRecovery(User, cancellationToken);
        if (result is { Reason: OnePasswordIneligibility.Cap, RetryAfterSeconds: { } retryAfter })
        {
            Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        }
        return result.Outcome switch
        {
            OnePasswordActionOutcome.Ok or OnePasswordActionOutcome.Pending => StatusCode(
                StatusCodes.Status202Accepted,
                _apiResourceFactory.Convert(result.View)
            ),
            OnePasswordActionOutcome.NotEligible when result.Reason == OnePasswordIneligibility.Cap => Refusal(
                StatusCodes.Status429TooManyRequests,
                "Too many recoveries",
                "Too many 1Password recoveries have started recently. Try again when a slot opens.",
                result.Reason
            ),
            OnePasswordActionOutcome.NotEligible => Refusal(
                StatusCodes.Status409Conflict,
                "Not eligible",
                "This 1Password account can't be recovered from the portal.",
                result.Reason
            ),
            _ => Refusal(
                StatusCodes.Status502BadGateway,
                "Recovery failed",
                "1Password recovery could not be started. Try again later.",
                OnePasswordIneligibility.Unavailable
            ),
        };
    }

    [HttpPost("recovery/complete")]
    [RequiresPermission("onepassword", "recover-own")]
    [SwaggerOperation(
        Summary = "Finish the caller's 1Password recovery",
        Description = "No body. Completes the recovery the portal started once the user has set their new "
            + "password. Takes up to a few minutes.",
        OperationId = "OnePasswordFinishRecovery"
    )]
    [SwaggerResponse(StatusCodes.Status200OK, "Recovery completed.", typeof(OnePasswordApiResource))]
    [SwaggerResponse(StatusCodes.Status403Forbidden, "Plain text: Missing permission recover-own.")]
    [SwaggerResponse(StatusCodes.Status404NotFound, "SS_OPMGMT_ENDPOINT is unset. Empty body.")]
    [SwaggerResponse(StatusCodes.Status503ServiceUnavailable, "Another completion is running. Try again shortly.")]
    [SwaggerResponse(
        StatusCodes.Status409Conflict,
        "No recovery started from the portal is in progress (reason none), the account is protected "
            + "(reason protected, and the request is Failed), or the recovery is not ready; usually because "
            + "the user has not set their new password yet (reason state).",
        typeof(ProblemDetails),
        "application/json"
    )]
    [SwaggerResponse(
        StatusCodes.Status502BadGateway,
        "op-mgmt failed or did not answer. The request stays Started and the job retries.",
        typeof(ProblemDetails),
        "application/json"
    )]
    public async Task<IActionResult> FinishRecovery(CancellationToken cancellationToken)
    {
        if (!_config.Enabled)
        {
            return NotFound();
        }

        var result = await _service.FinishRecovery(User, cancellationToken);
        if (result.Outcome == OnePasswordActionOutcome.Busy)
        {
            Response.Headers.RetryAfter = "30";
            return Refusal(
                StatusCodes.Status503ServiceUnavailable,
                "Another completion is running",
                "The portal will check your recovery again. You can also try again shortly.",
                OpMgmtRefusal.Busy
            );
        }
        return result.Outcome switch
        {
            OnePasswordActionOutcome.Ok => Ok(_apiResourceFactory.Convert(result.View)),
            OnePasswordActionOutcome.NoRecoveryInProgress => Refusal(
                StatusCodes.Status409Conflict,
                "No recovery in progress",
                "There is no 1Password recovery started from the portal to finish.",
                "none"
            ),
            OnePasswordActionOutcome.NotEligible when result.Reason == OnePasswordIneligibility.Protected => Refusal(
                StatusCodes.Status409Conflict,
                "Protected account",
                "This 1Password account is in a protected group, so Cloud Engineering has to finish the recovery.",
                result.Reason
            ),
            OnePasswordActionOutcome.NotEligible => Refusal(
                StatusCodes.Status409Conflict,
                "Not ready",
                "1Password did not accept the completion. Set your new password from the recovery email first.",
                result.Reason
            ),
            _ => Refusal(
                StatusCodes.Status502BadGateway,
                "Recovery failed",
                "The portal could not confirm completion. It will check with 1Password again.",
                OnePasswordIneligibility.Unavailable
            ),
        };
    }

    private static ObjectResult Refusal(int status, string title, string detail, OnePasswordIneligibility? reason) =>
        Refusal(status, title, detail, (object?)reason);

    private static ObjectResult Refusal(int status, string title, string detail, string reason) =>
        Refusal(status, title, detail, (object)reason);

    // MVC's JSON converter preserves the enum's kebab-case values in problem details.
    private static ObjectResult Refusal(int status, string title, string detail, object? reason)
    {
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
        };
        problem.Extensions["reason"] = reason;
        return new ObjectResult(problem) { StatusCode = status };
    }
}
