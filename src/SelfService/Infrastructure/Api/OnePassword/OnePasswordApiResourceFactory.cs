using Microsoft.AspNetCore.Mvc;
using SelfService.Application;
using SelfService.Infrastructure.Api.Capabilities;

namespace SelfService.Infrastructure.Api.OnePassword;

public class OnePasswordApiResourceFactory
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly LinkGenerator _linkGenerator;

    public OnePasswordApiResourceFactory(IHttpContextAccessor httpContextAccessor, LinkGenerator linkGenerator)
    {
        _httpContextAccessor = httpContextAccessor;
        _linkGenerator = linkGenerator;
    }

    private HttpContext HttpContext =>
        _httpContextAccessor.HttpContext ?? throw new ApplicationException("Not in a http request context!");

    private static string GetNameOf<TController>()
        where TController : ControllerBase => typeof(TController).Name.Replace("Controller", "");

    public OnePasswordApiResource Convert(OnePasswordAccountView view)
    {
        return new OnePasswordApiResource
        {
            Account = view.Account is { } account
                ? new OnePasswordAccountApiResource
                {
                    Email = account.Email,
                    Name = account.Name,
                    State = account.State,
                }
                : null,
            Eligibility = new OnePasswordEligibilityApiResource { Eligible = view.Eligible, Reason = view.Reason },
            LastRequest = view.LastRequest is { } request
                ? new OnePasswordRecoveryRequestApiResource
                {
                    RequestedAt = request.RequestedAt,
                    Status = request.Status.ToString(),
                    CompletedAt = request.CompletedAt,
                    Confirmed = request.Confirmed,
                    LinkMayHaveExpired = view.LinkMayHaveExpired,
                }
                : null,
            CompletionDegraded = view.CompletionDegraded,
            TracksCurrentRecovery = view.TracksCurrentRecovery,
            Links = new OnePasswordLinks
            {
                Self = new ResourceLink(Href(nameof(OnePasswordController.GetMe)), "self", Allow.Get),
                BeginRecovery = view.Eligible
                    ? new ResourceLink(Href(nameof(OnePasswordController.BeginRecovery)), "related", Allow.Post)
                    : null,
                CompleteRecovery = view.CanFinish
                    ? new ResourceLink(Href(nameof(OnePasswordController.FinishRecovery)), "related", Allow.Post)
                    : null,
            },
        };
    }

    // The /me link to GET /me/onepassword.
    public ResourceLink MeLink() => new(Href(nameof(OnePasswordController.GetMe)), "related", Allow.Get);

    private string Href(string action) =>
        _linkGenerator.GetUriByAction(
            httpContext: HttpContext,
            action: action,
            controller: GetNameOf<OnePasswordController>()
        ) ?? "";
}
