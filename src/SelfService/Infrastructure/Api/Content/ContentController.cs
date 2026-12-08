using Microsoft.AspNetCore.Mvc;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Capabilities;

namespace SelfService.Infrastructure.Api.Content;

[Route("content")]
[ApiController]
[Produces("application/json")]
public class ContentController : ControllerBase
{
    private readonly IContentService _service;

    private readonly ApiResourceFactory _apiResourceFactory;

    public ContentController(IContentService service, ApiResourceFactory apiResourceFactory)
    {
        _service = service;
        _apiResourceFactory = apiResourceFactory;
    }

    [HttpGet("")]
    [ProducesResponseType(typeof(ContentListApiResource), StatusCodes.Status200OK)]
    public Task<IActionResult> List([FromQuery] ContentType? type, [FromQuery] ContentStatus? status) =>
        Execute(async () =>
        {
            if (
                !ModelState.IsValid
                || (type.HasValue && !Enum.IsDefined(type.Value))
                || (status.HasValue && !Enum.IsDefined(status.Value))
            )
                return BadRequest(new ProblemDetails { Title = "Invalid content filter." });
            var items = await _service.List(User.ToPortalUser(), type, status);
            return Ok(await _apiResourceFactory.ConvertContent(items, type, status));
        });

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ContentItemApiResource), StatusCodes.Status200OK)]
    public Task<IActionResult> Get(Guid id) =>
        Execute(async () =>
        {
            var item = await _service.Find(User.ToPortalUser(), ContentItemId.NewFrom(id));
            return item == null ? NotFound() : Ok(await _apiResourceFactory.Convert(item));
        });

    [HttpGet("highlighted")]
    [ProducesResponseType(typeof(ContentItemApiResource), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Highlighted() =>
        Execute(async () =>
        {
            var item = await _service.GetHighlighted();
            return item == null
                ? NoContent()
                : Ok(
                    (await _apiResourceFactory.Convert(item)) with
                    {
                        FrontpageSummary = item.EffectiveFrontpageSummary,
                    }
                );
        });

    [HttpPost("")]
    [ProducesResponseType(typeof(ContentItemApiResource), StatusCodes.Status201Created)]
    public Task<IActionResult> Create([FromBody] ContentCreateRequest? request) =>
        Execute(async () =>
        {
            if (!ModelState.IsValid || request == null)
                return ValidationProblem(ModelState);
            var item = await _service.Create(User.ToPortalUser(), request.ToDomain());
            return CreatedAtAction(nameof(Get), new { id = (Guid)item.Id }, await _apiResourceFactory.Convert(item));
        });

    [HttpPatch("{id:guid}")]
    [ProducesResponseType(typeof(ContentItemApiResource), StatusCodes.Status200OK)]
    public Task<IActionResult> Update(Guid id, [FromBody] ContentUpdateRequest? request) =>
        Execute(async () =>
        {
            if (!ModelState.IsValid || request == null)
                return ValidationProblem(ModelState);
            var item = await _service.Update(User.ToPortalUser(), ContentItemId.NewFrom(id), request.ToDomain());
            return Ok(await _apiResourceFactory.Convert(item));
        });

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> Delete(Guid id) =>
        Execute(async () =>
        {
            await _service.Delete(User.ToPortalUser(), ContentItemId.NewFrom(id));
            return NoContent();
        });

    private async Task<IActionResult> Execute(Func<Task<IActionResult>> action)
    {
        if (!User.TryGetUserId(out _))
            return Unauthorized();
        try
        {
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ProblemDetails { Title = "Content operation not permitted." }
            );
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ProblemDetails { Title = "Invalid content request.", Detail = exception.Message });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
