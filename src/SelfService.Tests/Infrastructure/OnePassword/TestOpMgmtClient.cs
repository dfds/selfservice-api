using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using SelfService.Infrastructure.OnePassword;
using SelfService.Tests.TestDoubles;

namespace SelfService.Tests.Infrastructure.OnePassword;

public class TestOpMgmtClient
{
    private const string UserJson = """
        {"id":"ABCDEFGHIJKLMNOPQRSTUVWXYZ","email":"jane.doe@dfds.com","name":"Jane Doe","state":"ACTIVE","type":"MEMBER","protected":true,"updatedAt":"2026-11-30T13:31:42Z","lastAuthAt":"2026-11-30T13:29:48Z"}
        """;

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public List<(HttpRequestMessage Request, string? Body)> Requests { get; } = new();

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public StubHandler(HttpStatusCode status, string body)
            : this(_ => new HttpResponseMessage(status) { Content = new StringContent(body) }) { }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            return _respond(request);
        }
    }

    private sealed class StubTokenProvider(string? token) : IOpMgmtTokenProvider
    {
        public Task<string?> GetAccessToken(CancellationToken cancellationToken = default) => Task.FromResult(token);
    }

    private static OpMgmtClient NewClient(
        StubHandler handler,
        string? endpoint = "http://op-mgmt:8080",
        string? token = null
    ) =>
        new(
            new HttpClient(handler),
            new OpMgmtConfig(endpoint, ""),
            new StubTokenProvider(token),
            NullLogger<OpMgmtClient>.Instance
        );

    [Fact]
    public async Task by_email_escapes_the_address_and_sends_the_actor_and_token()
    {
        var handler = new StubHandler(HttpStatusCode.OK, UserJson);

        var result = await NewClient(handler, token: "t0k").GetUserByEmail("jane+x@dfds.com", "jane.doe@dfds.com");

        Assert.Equal(OpMgmtOutcome.Ok, result.Outcome);
        Assert.Equal("ABCDEFGHIJKLMNOPQRSTUVWXYZ", result.User!.Id);
        Assert.True(result.User.Protected);
        Assert.Equal("ACTIVE", result.State);
        Assert.Equal(new DateTime(2026, 11, 30, 13, 31, 42, DateTimeKind.Utc), result.User.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, result.User.LastAuthAtUtc!.Value.Kind);
        Assert.Equal(new DateTime(2026, 11, 30, 13, 29, 48, DateTimeKind.Utc), result.User.LastAuthAtUtc);
        var (request, _) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("http://op-mgmt:8080/api/v1/users/by-email/jane%2Bx%40dfds.com", request.RequestUri!.AbsoluteUri);
        Assert.Equal("jane.doe@dfds.com", Assert.Single(request.Headers.GetValues("X-Acting-User")));
        Assert.Equal("Bearer t0k", request.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task no_token_sends_no_authorization_header()
    {
        var handler = new StubHandler(HttpStatusCode.OK, UserJson);

        await NewClient(handler).GetUser("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "job");

        Assert.Null(Assert.Single(handler.Requests).Request.Headers.Authorization);
    }

    [Fact]
    public async Task begin_posts_the_email()
    {
        var handler = new StubHandler(HttpStatusCode.Accepted, UserJson.Replace("ACTIVE", "RECOVERY_STARTED"));

        var result = await NewClient(handler).BeginRecovery("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane.doe@dfds.com", "jane");

        Assert.Equal(OpMgmtOutcome.Ok, result.Outcome);
        Assert.Equal(202, result.StatusCode);
        Assert.Equal(OnePasswordUserState.RecoveryStarted, result.State);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.EndsWith("/api/v1/users/ABCDEFGHIJKLMNOPQRSTUVWXYZ/recovery", request.RequestUri!.AbsolutePath);
        Assert.Equal("jane.doe@dfds.com", JsonDocument.Parse(body!).RootElement.GetProperty("email").GetString());
    }

    [Fact]
    public async Task complete_posts_to_the_complete_route()
    {
        var handler = new StubHandler(HttpStatusCode.OK, UserJson);

        var snapshot = FakeOpMgmtClient.User(OnePasswordUserState.RecoveryAccepted);
        await NewClient(handler).CompleteRecovery("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane.doe@dfds.com", "jane", snapshot);

        var (request, body) = Assert.Single(handler.Requests);
        Assert.EndsWith("/api/v1/users/ABCDEFGHIJKLMNOPQRSTUVWXYZ/recovery/complete", request.RequestUri!.AbsolutePath);
        var posted = JsonDocument.Parse(body!).RootElement;
        Assert.Equal(snapshot.UpdatedAt, posted.GetProperty("updatedAt").GetString());
        Assert.Equal(snapshot.LastAuthAt, posted.GetProperty("lastAuthAt").GetString());
    }

    [Fact]
    public async Task not_found_is_not_found()
    {
        var handler = new StubHandler(HttpStatusCode.NotFound, """{"error":"user not found","reason":"not-found"}""");

        var result = await NewClient(handler).GetUserByEmail("jane.doe@dfds.com", "jane");

        Assert.Equal(OpMgmtOutcome.NotFound, result.Outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "protected")]
    [InlineData(HttpStatusCode.Conflict, "state")]
    [InlineData(HttpStatusCode.TooManyRequests, "cap")]
    public async Task refusals_carry_reason_and_state(HttpStatusCode status, string reason)
    {
        var handler = new StubHandler(
            status,
            $$"""{"error":"not eligible","reason":"{{reason}}","id":"ABCDEFGHIJKLMNOPQRSTUVWXYZ","state":"ACTIVE"}"""
        );

        var result = await NewClient(handler).BeginRecovery("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane.doe@dfds.com", "jane");

        Assert.Equal(OpMgmtOutcome.Refused, result.Outcome);
        Assert.Equal((int)status, result.StatusCode);
        Assert.Equal(reason, result.Reason);
        Assert.Equal("ACTIVE", result.State);
    }

    [Fact]
    public async Task cap_refusal_carries_the_retry_after_delay()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent("""{"reason":"cap"}"""),
            Headers = { RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(60)) },
        });

        var result = await NewClient(handler).BeginRecovery("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane.doe@dfds.com", "jane");

        Assert.Equal(OpMgmtOutcome.Refused, result.Outcome);
        Assert.Equal(60, result.RetryAfterSeconds);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "")]
    [InlineData(HttpStatusCode.Unauthorized, "")]
    [InlineData(HttpStatusCode.BadRequest, """{"error":"invalid user id"}""")]
    [InlineData(HttpStatusCode.BadGateway, """{"error":"1Password operation failed"}""")]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, "{}")]
    [InlineData(HttpStatusCode.Conflict, "{}")]
    public async Task anything_else_is_unavailable(HttpStatusCode status, string body)
    {
        var handler = new StubHandler(status, body);

        var result = await NewClient(handler).GetUser("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane");

        Assert.Equal(OpMgmtOutcome.Unavailable, result.Outcome);
        Assert.Equal((int)status, result.StatusCode);
    }

    [Fact]
    public async Task a_completer_failure_is_unavailable_with_its_reason()
    {
        var handler = new StubHandler(
            HttpStatusCode.BadGateway,
            """{"error":"recovery completion failed","reason":"completer"}"""
        );

        var result = await NewClient(handler)
            .CompleteRecovery("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane.doe@dfds.com", "jane", FakeOpMgmtClient.User());

        Assert.Equal(OpMgmtOutcome.Unavailable, result.Outcome);
        Assert.True(result.CompleterFailed);
        Assert.False(OpMgmtResult.Unavailable(502).CompleterFailed);
    }

    [Fact]
    public async Task transport_failure_is_unavailable()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));

        var result = await NewClient(handler).GetUser("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane");

        Assert.Equal(OpMgmtOutcome.Unavailable, result.Outcome);
        Assert.Equal(0, result.StatusCode);
    }

    [Fact]
    public async Task unset_endpoint_sends_nothing()
    {
        var handler = new StubHandler(HttpStatusCode.OK, UserJson);

        var result = await NewClient(handler, endpoint: null).GetUser("ABCDEFGHIJKLMNOPQRSTUVWXYZ", "jane");

        Assert.Equal(OpMgmtOutcome.Unavailable, result.Outcome);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task status_reads_completer_health()
    {
        var handler = new StubHandler(
            HttpStatusCode.OK,
            """{"completerHealthy":false,"probedAt":"2026-11-30T15:41:10Z"}"""
        );

        var status = await NewClient(handler).GetStatus();

        Assert.False(status!.CompleterHealthy);
        Assert.EndsWith("/api/v1/status", Assert.Single(handler.Requests).Request.RequestUri!.AbsolutePath);
    }

    [Fact]
    public async Task status_failure_is_null()
    {
        var handler = new StubHandler(HttpStatusCode.BadGateway, "");

        Assert.Null(await NewClient(handler).GetStatus());
    }

    [Fact]
    public async Task status_cache_asks_once_per_minute_and_keeps_the_last_answer()
    {
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        var cache = new OpMgmtStatusCache(() => now);
        var client = new SelfService.Tests.TestDoubles.FakeOpMgmtClient
        {
            Status = new OpMgmtStatusDto { CompleterHealthy = false },
        };

        Assert.False(await cache.CompleterHealthy(client, default));
        Assert.False(await cache.CompleterHealthy(client, default));
        Assert.Equal(1, client.StatusCalls);

        now += OpMgmtStatusCache.Ttl;
        client.Status = null;
        Assert.False(await cache.CompleterHealthy(client, default));
        Assert.Equal(2, client.StatusCalls);
    }
}
