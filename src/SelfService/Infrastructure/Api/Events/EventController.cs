using Microsoft.AspNetCore.Mvc;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Capabilities;
using SelfService.Infrastructure.Persistence;
using EventId = SelfService.Domain.Models.EventId;

namespace SelfService.Infrastructure.Api.Events;

[Route("events")]
[Produces("application/json")]
[ApiController]
public class EventController : ControllerBase
{
    private readonly ApiResourceFactory _apiResourceFactory;
    private readonly LegacyEventAdapter _eventService;
    private readonly IAuthorizationService _authorizationService;
    private readonly IEventSignupService _eventSignups;

    public EventController(
        ApiResourceFactory apiResourceFactory,
        LegacyEventAdapter eventService,
        IAuthorizationService authorizationService,
        IEventSignupService eventSignups
    )
    {
        _apiResourceFactory = apiResourceFactory;
        _eventService = eventService;
        _authorizationService = authorizationService;
        _eventSignups = eventSignups;
    }

    [HttpGet("")]
    [ProducesResponseType(typeof(EventsApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> GetEvents()
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Access Denied!",
                    Detail = $"Value \"{User.GetUserId()}\" is not a valid user id.",
                }
            );
        }

        var events = await _eventService.List(User.ToPortalUser());

        return Ok(await _apiResourceFactory.Convert(events));
    }

    [HttpPost("")]
    [ProducesResponseType(typeof(EventApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> CreateEvent([FromBody] EventCreateRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Access Denied!",
                    Detail = $"Value \"{User.GetUserId()}\" is not a valid user id.",
                }
            );
        }

        if (!await _authorizationService.CanCreateEvent(User.ToPortalUser()))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Unauthorized",
                    Detail = "You are not authorized to create events. Only cloud engineers can perform this action.",
                }
            );
        }

        try
        {
            var createdEvent = await _eventService.Create(User.ToPortalUser(), request);
            return Ok(await _apiResourceFactory.Convert(createdEvent));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid Request", Detail = exception.Message });
        }
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(EventApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> GetEvent(EventId id)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Access Denied!",
                    Detail = $"Value \"{User.GetUserId()}\" is not a valid user id.",
                }
            );
        }

        try
        {
            var eventModel = await _eventService.Find(User.ToPortalUser(), id);
            return Ok(await _apiResourceFactory.Convert(eventModel));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(
                new ProblemDetails { Title = "Not Found", Detail = $"Event with id '{id}' was not found." }
            );
        }
    }

    [HttpPost("{id}")]
    [ProducesResponseType(typeof(EventApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> UpdateEvent(EventId id, [FromBody] EventUpdateRequest request)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Access Denied!",
                    Detail = $"Value \"{User.GetUserId()}\" is not a valid user id.",
                }
            );
        }

        if (!await _authorizationService.CanUpdateEvent(User.ToPortalUser()))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Unauthorized",
                    Detail = "You are not authorized to update events. Only cloud engineers can perform this action.",
                }
            );
        }

        try
        {
            var updatedEvent = await _eventService.Update(User.ToPortalUser(), id, request);
            return Ok(await _apiResourceFactory.Convert(updatedEvent));
        }
        catch (KeyNotFoundException)
        {
            return NotFound(
                new ProblemDetails { Title = "Not Found", Detail = $"Event with id '{id}' was not found." }
            );
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid Request", Detail = exception.Message });
        }
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> DeleteEvent(EventId id)
    {
        if (!User.TryGetUserId(out var userId))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Access Denied!",
                    Detail = $"Value \"{User.GetUserId()}\" is not a valid user id.",
                }
            );
        }

        if (!await _authorizationService.CanDeleteEvent(User.ToPortalUser()))
        {
            return Unauthorized(
                new ProblemDetails
                {
                    Title = "Unauthorized",
                    Detail = "You are not authorized to delete events. Only cloud engineers can perform this action.",
                }
            );
        }

        try
        {
            await _eventService.Delete(User.ToPortalUser(), id);
            return NoContent();
        }
        catch (KeyNotFoundException)
        {
            return NotFound(
                new ProblemDetails { Title = "Not Found", Detail = $"Event with id '{id}' was not found." }
            );
        }
    }

    [HttpGet("signups")]
    [ProducesResponseType(typeof(EventSignupsApiResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> GetActiveSignups() => ReadSignups(nameof(GetActiveSignups));

    // Only the frontend-used signup route survives; this does not restore demo-recording CRUD.
    [HttpGet("/demos/signups")]
    [ProducesResponseType(typeof(EventSignupsApiResponse), StatusCodes.Status200OK)]
    public Task<IActionResult> GetLegacySignups() => ReadSignups(nameof(GetLegacySignups));

    private async Task<IActionResult> ReadSignups(string action)
    {
        if (!User.TryGetUserId(out _))
            return Unauthorized(
                new ProblemDetails { Title = "Unauthorized", Detail = "You are not authorized to perform this action" }
            );
        // Preserve the existing signup-list authorization; this endpoint exposes member email addresses.
        if (!await _authorizationService.CanSynchronizeAwsECRAndDatabaseECR(User.ToPortalUser()))
            return Unauthorized();
        return Ok(_apiResourceFactory.Convert(await _eventSignups.GetActiveSignups(), action));
    }

    [HttpGet("upcoming")]
    [ProducesResponseType(typeof(UpcomingEventsApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> GetUpcomingEvents()
    {
        var upcomingEvents = await _eventService.Upcoming(User.ToPortalUser());
        var latestHeldEvent = await _eventService.LatestHeld(User.ToPortalUser());

        return Ok(await _apiResourceFactory.ConvertUpcomingEvents(upcomingEvents, latestHeldEvent));
    }
}
