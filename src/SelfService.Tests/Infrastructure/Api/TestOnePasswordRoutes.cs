using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SelfService.Application;
using SelfService.Domain.Models;
using SelfService.Infrastructure.OnePassword;
using SelfService.Infrastructure.Persistence;
using SelfService.Tests.Application;
using SelfService.Tests.TestDoubles;

namespace SelfService.Tests.Infrastructure.Api;

public class TestOnePasswordRoutes
{
    private const string Caller = "jane.doe@dfds.com";
    private const string OpId = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private sealed record Setup(ApiApplication Application, FakeOpMgmtClient Client, SelfServiceDbContext DbContext)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Application.DisposeAsync();
    }

    private static async Task<Setup> NewApplication(bool permitted = true, bool enabled = true)
    {
        var fixture = await RbacTestData.NewInMemoryFixture(
            true,
            new List<RbacPermissionGrant>(),
            new List<RbacRoleGrant>(),
            new List<RbacGroup>()
        );
        if (permitted)
        {
            await RbacTestData.SeedGuestRole(
                fixture.DbContext,
                (RbacNamespace.OnePassword, "recover-own", RbacAccessType.Global)
            );
        }

        var client = new FakeOpMgmtClient();
        var application = fixture.ApiApplication;
        application.ReplaceConfiguration("SS_MIDDLEWARE_AUTHCHECKER_DISABLE", "false");
        application.ReplaceService<IOpMgmtClient>(client);
        application.ReplaceService(new OpMgmtConfig(enabled ? "http://op-mgmt:8080" : null, ""));
        // The builder's dummy returns null, which GET /me can't handle.
        application.ReplaceService<IFavouriteRepository>(new FavouriteRepository(fixture.DbContext));
        application.ConfigureFakeAuthentication(o =>
        {
            o.Name = Caller;
            o.Upn = Caller;
        });
        return new Setup(application, client, fixture.DbContext);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static async Task<OnePasswordRecoveryRequest> SeedStarted(Setup setup)
    {
        var requestedAt = DateTime.UtcNow.AddMinutes(-2);
        var request = new OnePasswordRecoveryRequest(
            Guid.NewGuid(),
            UserId.Parse(Caller),
            OpId,
            Caller,
            requestedAt,
            confirmedAt: requestedAt,
            lastAuthAt: DateTime.Parse(FakeOpMgmtClient.LastAuth).ToUniversalTime(),
            beginUpdatedAt: FakeOpMgmtClient.RecoveryBegan
        );
        setup.DbContext.OnePasswordRecoveryRequests.Add(request);
        await setup.DbContext.SaveChangesAsync();
        return request;
    }

    private static bool HasLink(JsonElement body, string name) =>
        body.GetProperty("_links").TryGetProperty(name, out _);

    [Fact]
    public async Task get_returns_an_eligible_account_with_a_begin_link()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        using var http = setup.Application.CreateClient();

        var response = await http.GetAsync("/me/onepassword");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await Json(response);
        Assert.Equal(Caller, body.GetProperty("account").GetProperty("email").GetString());
        Assert.Equal("ACTIVE", body.GetProperty("account").GetProperty("state").GetString());
        Assert.False(body.GetProperty("account").TryGetProperty("id", out _));
        Assert.True(body.GetProperty("eligibility").GetProperty("eligible").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("eligibility").GetProperty("reason").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("lastRequest").ValueKind);
        Assert.False(body.GetProperty("completionDegraded").GetBoolean());
        var links = body.GetProperty("_links");
        Assert.EndsWith("/me/onepassword", links.GetProperty("self").GetProperty("href").GetString());
        Assert.EndsWith("/me/onepassword/recovery", links.GetProperty("beginRecovery").GetProperty("href").GetString());
        Assert.Equal("POST", links.GetProperty("beginRecovery").GetProperty("allow")[0].GetString());
        Assert.False(HasLink(body, "completeRecovery"));
        Assert.Equal((Caller, Caller), Assert.Single(setup.Client.ByEmailCalls));
    }

    [Fact]
    public async Task get_without_a_match_has_no_account_and_no_begin_link()
    {
        await using var setup = await NewApplication();
        using var http = setup.Application.CreateClient();

        var body = await Json(await http.GetAsync("/me/onepassword"));

        Assert.Equal(JsonValueKind.Null, body.GetProperty("account").ValueKind);
        Assert.Equal("not-found", body.GetProperty("eligibility").GetProperty("reason").GetString());
        Assert.False(HasLink(body, "beginRecovery"));
    }

    [Fact]
    public async Task get_for_a_protected_account_has_no_begin_link()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(isProtected: true));
        using var http = setup.Application.CreateClient();

        var body = await Json(await http.GetAsync("/me/onepassword"));

        Assert.Equal("protected", body.GetProperty("eligibility").GetProperty("reason").GetString());
        Assert.False(HasLink(body, "beginRecovery"));
    }

    [Fact]
    public async Task get_offers_finish_for_an_accepted_recovery_the_portal_started()
    {
        await using var setup = await NewApplication();
        await SeedStarted(setup);
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(
            FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)
        );
        using var http = setup.Application.CreateClient();

        var body = await Json(await http.GetAsync("/me/onepassword"));

        Assert.Equal("Started", body.GetProperty("lastRequest").GetProperty("status").GetString());
        Assert.EndsWith(
            "/me/onepassword/recovery/complete",
            body.GetProperty("_links").GetProperty("completeRecovery").GetProperty("href").GetString()
        );
        Assert.False(HasLink(body, "beginRecovery"));
    }

    [Fact]
    public async Task get_without_finish_while_the_user_has_not_accepted()
    {
        await using var setup = await NewApplication();
        await SeedStarted(setup);
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted));
        using var http = setup.Application.CreateClient();

        var body = await Json(await http.GetAsync("/me/onepassword"));

        Assert.False(HasLink(body, "completeRecovery"));
    }

    [Fact]
    public async Task get_reports_degraded_completion()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        setup.Client.Status = new OpMgmtStatusDto { CompleterHealthy = false };
        using var http = setup.Application.CreateClient();

        var body = await Json(await http.GetAsync("/me/onepassword"));

        Assert.True(body.GetProperty("completionDegraded").GetBoolean());
    }

    [Theory]
    [InlineData("GET", "/me/onepassword")]
    [InlineData("POST", "/me/onepassword/recovery")]
    [InlineData("POST", "/me/onepassword/recovery/complete")]
    public async Task routes_are_forbidden_without_recover_own(string method, string path)
    {
        await using var setup = await NewApplication(permitted: false);
        using var http = setup.Application.CreateClient();

        var response = await http.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(setup.Client.ByEmailCalls);
    }

    [Theory]
    [InlineData("GET", "/me/onepassword")]
    [InlineData("POST", "/me/onepassword/recovery")]
    [InlineData("POST", "/me/onepassword/recovery/complete")]
    public async Task routes_are_not_found_while_op_mgmt_is_unset(string method, string path)
    {
        await using var setup = await NewApplication(enabled: false);
        using var http = setup.Application.CreateClient();

        var response = await http.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(setup.Client.ByEmailCalls);
    }

    [Fact]
    public async Task begin_is_accepted_and_records_a_started_request()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        setup.Client.Begin.Enqueue(
            FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted), 202)
        );
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await Json(response);
        Assert.Equal("RECOVERY_STARTED", body.GetProperty("account").GetProperty("state").GetString());
        Assert.Equal("Started", body.GetProperty("lastRequest").GetProperty("status").GetString());
        Assert.False(HasLink(body, "beginRecovery"));
        Assert.Equal((OpId, Caller, Caller), Assert.Single(setup.Client.BeginCalls));
        var row = await setup.DbContext.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync();
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
    }

    [Fact]
    public async Task begin_when_not_eligible_is_a_conflict_with_the_reason()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(isProtected: true));
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("protected", (await Json(response)).GetProperty("reason").GetString());
        Assert.Empty(setup.Client.BeginCalls);
    }

    [Fact]
    public async Task begin_over_the_cap_is_too_many_requests()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        setup.Client.Begin.Enqueue(
            FakeOpMgmtClient.Refused(429, OpMgmtRefusal.Cap, OnePasswordUserState.Active) with
            {
                RetryAfterSeconds = 60,
            }
        );
        using var http = setup.Application.CreateClient();
        http.DefaultRequestHeaders.Add("Origin", "https://portal.example.com");

        var response = await http.PostAsync("/me/onepassword/recovery", null);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), response.Headers.RetryAfter?.Delta);
        Assert.Contains("Retry-After", response.Headers.GetValues("Access-Control-Expose-Headers"));
        Assert.Equal("cap", (await Json(response)).GetProperty("reason").GetString());

        var after = await Json(await http.GetAsync("/me/onepassword"));
        Assert.True(HasLink(after, "beginRecovery"));
        Assert.Equal("Failed", after.GetProperty("lastRequest").GetProperty("status").GetString());
        setup.Client.Begin.Enqueue(
            FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryStarted), 202)
        );
        Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsync("/me/onepassword/recovery", null)).StatusCode);
    }

    [Fact]
    public async Task begin_with_a_gateway_error_is_accepted_and_unconfirmed()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        setup.Client.Begin.Enqueue(OpMgmtResult.Unavailable(502));
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var row = await setup.DbContext.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync();
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
        Assert.Null(row.ConfirmedAt);
    }

    [Fact]
    public async Task begin_with_a_lost_answer_is_accepted_and_unconfirmed()
    {
        await using var setup = await NewApplication();
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        setup.Client.Begin.Enqueue(OpMgmtResult.Unavailable(0));
        setup.Client.ById.Enqueue(OpMgmtResult.Unavailable(0));
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery", null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var lastRequest = (await Json(response)).GetProperty("lastRequest");
        Assert.Equal("Started", lastRequest.GetProperty("status").GetString());
        Assert.False(lastRequest.GetProperty("confirmed").GetBoolean());
    }

    [Fact]
    public async Task finish_on_a_protected_account_is_a_conflict_with_reason_protected()
    {
        await using var setup = await NewApplication();
        await SeedStarted(setup);
        setup.Client.ById.Enqueue(
            FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted, isProtected: true))
        );
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery/complete", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("protected", (await Json(response)).GetProperty("reason").GetString());
        Assert.Empty(setup.Client.CompleteCalls);
    }

    [Fact]
    public async Task finish_without_a_started_request_is_a_conflict()
    {
        await using var setup = await NewApplication();
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery/complete", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("none", (await Json(response)).GetProperty("reason").GetString());
        Assert.Empty(setup.Client.CompleteCalls);
    }

    [Fact]
    public async Task finish_completes_and_marks_the_request()
    {
        await using var setup = await NewApplication();
        var request = await SeedStarted(setup);
        setup.Client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        setup.Client.Complete.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));
        setup.Client.ByEmail[Caller] = FakeOpMgmtClient.Ok(FakeOpMgmtClient.User());
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery/complete", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Completed", (await Json(response)).GetProperty("lastRequest").GetProperty("status").GetString());
        Assert.Equal((OpId, Caller, Caller), Assert.Single(setup.Client.CompleteCalls));
        var row = await setup.DbContext.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        Assert.Equal(OnePasswordRecoveryCompletedBy.Portal, row.CompletedBy);
    }

    [Fact]
    public async Task finish_finding_the_user_active_reports_no_recovery_to_finish()
    {
        await using var setup = await NewApplication();
        await SeedStarted(setup);
        setup.Client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User()));
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery/complete", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("none", (await Json(response)).GetProperty("reason").GetString());
        Assert.Empty(setup.Client.CompleteCalls);
    }

    [Fact]
    public async Task finish_failure_is_a_bad_gateway_and_keeps_the_request_started()
    {
        await using var setup = await NewApplication();
        var request = await SeedStarted(setup);
        setup.Client.ById.Enqueue(FakeOpMgmtClient.Ok(FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted)));
        setup.Client.Complete.Enqueue(OpMgmtResult.Unavailable(502));
        using var http = setup.Application.CreateClient();

        var response = await http.PostAsync("/me/onepassword/recovery/complete", null);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var row = await setup.DbContext.OnePasswordRecoveryRequests.AsNoTracking().SingleAsync(x => x.Id == request.Id);
        Assert.Equal(OnePasswordRecoveryStatus.Started, row.Status);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task me_links_to_onepassword_only_with_the_permission_and_endpoint(
        bool permitted,
        bool enabled,
        bool expected
    )
    {
        await using var setup = await NewApplication(permitted, enabled);
        using var http = setup.Application.CreateClient();

        var response = await http.GetAsync("/me");

        Assert.True(
            response.IsSuccessStatusCode,
            $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}"
        );
        var body = await Json(response);
        Assert.Equal(expected, HasLink(body, "onePassword"));
        if (expected)
        {
            Assert.EndsWith(
                "/me/onepassword",
                body.GetProperty("_links").GetProperty("onePassword").GetProperty("href").GetString()
            );
        }
        Assert.Empty(setup.Client.ByEmailCalls);
    }
}
