using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SelfService.Application;
using SelfService.Domain.Models;
using SelfService.Domain.Queries;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Capabilities;
using SelfService.Infrastructure.Api.OnePassword;
using SelfService.Infrastructure.OnePassword;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Infrastructure.Api.Me;

[Route("me")]
[Produces("application/json")]
[ApiController]
public class MeController : ControllerBase
{
    private readonly IMyCapabilitiesQuery _myCapabilitiesQuery;
    private readonly IMyCapabilitiesOutstandingActionsQuery _outstandingActionsQuery;
    private readonly IRbacApplicationService _rbacApplicationService;
    private readonly SelfServiceDbContext _dbContext;
    private readonly IHostEnvironment _hostEnvironment;
    private readonly ApiResourceFactory _apiResourceFactory;
    private readonly IMemberRepository _memberRepository;
    private readonly IMemberApplicationService _memberApplicationService;
    private readonly IFavouriteRepository _favouriteRepository;
    private readonly OpMgmtConfig _opMgmtConfig;
    private readonly IAuthorizationService _authorizationService;
    private readonly OnePasswordApiResourceFactory _onePasswordApiResourceFactory;

    public MeController(
        IMyCapabilitiesQuery myCapabilitiesQuery,
        IMyCapabilitiesOutstandingActionsQuery outstandingActionsQuery,
        IRbacApplicationService rbacApplicationService,
        SelfServiceDbContext dbContext,
        IHostEnvironment hostEnvironment,
        ApiResourceFactory apiResourceFactory,
        IMemberRepository memberRepository,
        IMemberApplicationService memberApplicationService,
        IFavouriteRepository favouriteRepository,
        OpMgmtConfig opMgmtConfig,
        IAuthorizationService authorizationService,
        OnePasswordApiResourceFactory onePasswordApiResourceFactory
    )
    {
        _myCapabilitiesQuery = myCapabilitiesQuery;
        _outstandingActionsQuery = outstandingActionsQuery;
        _rbacApplicationService = rbacApplicationService;
        _dbContext = dbContext;
        _hostEnvironment = hostEnvironment;
        _apiResourceFactory = apiResourceFactory;
        _memberRepository = memberRepository;
        _memberApplicationService = memberApplicationService;
        _favouriteRepository = favouriteRepository;
        _opMgmtConfig = opMgmtConfig;
        _authorizationService = authorizationService;
        _onePasswordApiResourceFactory = onePasswordApiResourceFactory;
    }

    [HttpGet("")]
    public async Task<IActionResult> GetMe()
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

        var capabilities = (await _myCapabilitiesQuery.FindBy(userId)).ToList();
        var favourites = await _favouriteRepository.GetAllFavouritesForUserId(userId);
        var favouritedCapabilityIds = favourites.Select(x => x.CapabilityId).ToHashSet();
        var outstandingActions = await _outstandingActionsQuery.FindFor(capabilities);
        var ownedCapabilityIds = await GetOwnedCapabilityIds(userId);

        var annotatedCapabilities = capabilities
            .Select(c =>
            {
                var actions = outstandingActions.GetValueOrDefault(c.Id, CapabilityOutstandingActions.None);
                return (
                    Capability: c,
                    OutstandingActions: actions,
                    PriorityScore: CapabilityPriorityScore.Compute(c, actions, ownedCapabilityIds)
                );
            })
            .OrderByDescending(x => x.PriorityScore);

        var member = await _memberRepository.FindBy(userId);

        var onePassword =
            _opMgmtConfig.Enabled && await _authorizationService.CanRecoverOwnOnePasswordAccount(User.ToPortalUser())
                ? _onePasswordApiResourceFactory.MeLink()
                : null;

        return Ok(
            _apiResourceFactory.Convert(
                userId,
                annotatedCapabilities,
                member,
                _hostEnvironment.IsDevelopment(),
                favouritedCapabilityIds,
                onePassword
            )
        );
    }

    private async Task<IReadOnlySet<CapabilityId>> GetOwnedCapabilityIds(UserId userId)
    {
        var assignableRoles = await _rbacApplicationService.GetAssignableRoles();
        var ownerRoleId = assignableRoles.FirstOrDefault(r => r.Name == "Owner")?.Id;
        if (ownerRoleId is null)
            return new HashSet<CapabilityId>();

        var userRoleGrants = await _rbacApplicationService.GetRoleGrantsForUser(userId);
        var ownedCapabilityIds = new HashSet<CapabilityId>();

        foreach (
            var roleGrant in userRoleGrants.Where(rg =>
                rg.RoleId == ownerRoleId
                && rg.Type == RbacAccessType.Capability
                && !string.IsNullOrWhiteSpace(rg.Resource)
            )
        )
        {
            if (CapabilityId.TryParse(roleGrant.Resource!, out var capabilityId))
            {
                ownedCapabilityIds.Add(capabilityId);
            }
        }

        return ownedCapabilityIds;
    }

    [HttpPut("personalinformation")]
    public async Task<IActionResult> UpdatePersonalInformation([FromBody] UpdatePersonalInformationRequest request)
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

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return BadRequest(
                new ProblemDetails
                {
                    Title = "Invalid email",
                    Detail = $"Email \"{request.Email}\" for user \"{userId}\" is not valid.",
                }
            );
        }

        await _memberApplicationService.RegisterUserProfile(userId, request.Name ?? "", request.Email);

        return NoContent();
    }

    [HttpGet("settings")]
    [ProducesResponseType(typeof(UserSettings), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetUserSettings()
    {
        if (!User.TryGetUserId(out var userId))
            return Unauthorized();
        var member = await _memberRepository.FindBy(userId);
        return Ok(member?.UserSettings ?? UserSettings.Default);
    }

    [HttpPost("settings")]
    public async Task<IActionResult> UpdateUserSettings([FromBody] UserSettingsUpdateRequest? request)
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

        if (!ModelState.IsValid || request == null)
            return ValidationProblem(ModelState);
        await _memberApplicationService.SetUserSettings(userId, request.ToDomain());
        return NoContent();
    }

    private async Task<Stat[]> ComposeStats()
    {
        return new Stat[]
        {
            new Stat(
                Title: "Capabilities",
                Value: await _dbContext
                    .Capabilities.Where(x => x.Status != CapabilityStatusOptions.Deleted)
                    .CountAsync()
            ),
            new Stat(Title: "AWS Accounts", Value: await _dbContext.AwsAccounts.CountAsync()),
            new Stat(Title: "Kubernetes Clusters", Value: 1),
            new Stat(Title: "Kafka Clusters", Value: await _dbContext.KafkaClusters.Where(x => x.Enabled).CountAsync()),
            new Stat(
                Title: "Public Topics",
                Value: await _dbContext.KafkaTopics.Where(x => ((string)x.Name).StartsWith("pub.")).CountAsync()
            ),
            new Stat(
                Title: "Private Topics",
                Value: await _dbContext.KafkaTopics.Where(x => !((string)x.Name).StartsWith("pub.")).CountAsync()
            ),
        };
    }
}

public class UpdatePersonalInformationRequest
{
    public string? Name { get; set; }
    public string? Email { get; set; }
}

public class MyProfileApiResource
{
    public string Id { get; set; } = "";
    public IEnumerable<CapabilityListItemApiResource> Capabilities { get; set; } =
        Enumerable.Empty<CapabilityListItemApiResource>();
    public bool AutoReloadTopics { get; set; } = true;
    public PersonalInformationApiResource PersonalInformation { get; set; } = new();

    [JsonPropertyName("_links")]
    public MyProfileLinks Links { get; set; }

    public class MyProfileLinks
    {
        public ResourceLink Self { get; set; }
        public ResourceLink PersonalInformation { get; set; }
        public ResourceLink PortalVisits { get; set; }
        public ResourceLink TopVisitors { get; set; }
        public ResourceLink UpdateUserSettings { get; set; }

        // GET /me/onepassword. Present only when op-mgmt is configured and the caller holds
        // onepassword/recover-own.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ResourceLink? OnePassword { get; set; }

        public MyProfileLinks(
            ResourceLink self,
            ResourceLink personalInformation,
            ResourceLink portalVisits,
            ResourceLink topVisitors,
            ResourceLink updateUserSettings,
            ResourceLink? onePassword = null
        )
        {
            Self = self;
            PersonalInformation = personalInformation;
            PortalVisits = portalVisits;
            TopVisitors = topVisitors;
            UpdateUserSettings = updateUserSettings;
            OnePassword = onePassword;
        }
    }

    public MyProfileApiResource(
        string id,
        IEnumerable<CapabilityListItemApiResource> capabilities,
        bool autoReloadTopics,
        PersonalInformationApiResource personalInformation,
        MyProfileLinks links
    )
    {
        Id = id;
        Capabilities = capabilities;
        AutoReloadTopics = autoReloadTopics;
        PersonalInformation = personalInformation;
        Links = links;
    }
}

public class PersonalInformationApiResource
{
    public static PersonalInformationApiResource Empty = new();
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public MyUserSettingsApiResource? UserSettings { get; set; }
}

public class MyUserSettingsApiResource
{
    // Keep /me stable for the current portal. GET /me/settings exposes the canonical contract.
    [JsonPropertyName("signedUpForDemos")]
    public bool SignedUpForEvents { get; set; }
    public bool ShowOnlyMyCapabilities { get; set; }
    public bool ShowDeletedCapabilities { get; set; }
    public List<string> SeenWhatsNewIds { get; set; }
    public List<string> DismissedWhatsNewIds { get; set; }
    public List<string> CompletedWhatsNewIds { get; set; }
    public List<string> SeenReleaseNoteIds { get; set; }

    public MyUserSettingsApiResource(UserSettings userSettings)
    {
        SignedUpForEvents = userSettings.SignedUpForEvents;
        ShowOnlyMyCapabilities = userSettings.ShowOnlyMyCapabilities;
        ShowDeletedCapabilities = userSettings.ShowDeletedCapabilities;
        SeenWhatsNewIds = userSettings.SeenWhatsNewIds;
        DismissedWhatsNewIds = userSettings.DismissedWhatsNewIds;
        CompletedWhatsNewIds = userSettings.CompletedWhatsNewIds;
        SeenReleaseNoteIds = userSettings.SeenReleaseNoteIds;
    }
}

public record Stat(string Title, int Value); // TODO [jandr@2023-04-20]: make this a domain concept maybe?!
