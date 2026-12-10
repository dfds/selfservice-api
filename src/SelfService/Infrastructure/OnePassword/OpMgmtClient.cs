using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace SelfService.Infrastructure.OnePassword;

/// <summary>
/// Client for op-mgmt, which runs the 1Password CLI as an automation account. actingUser is sent as
/// X-Acting-User and appears in op-mgmt's logs and Slack messages: the caller's UserId for portal
/// requests, <see cref="OpMgmtClient.JobActor"/> for the completion job.
/// </summary>
public interface IOpMgmtClient
{
    Task<OpMgmtResult> GetUserByEmail(string email, string actingUser, CancellationToken cancellationToken = default);
    Task<OpMgmtResult> GetUser(string id, string actingUser, CancellationToken cancellationToken = default);

    // email must be the caller's address; op-mgmt refuses when it isn't the user's.
    Task<OpMgmtResult> BeginRecovery(
        string id,
        string email,
        string actingUser,
        CancellationToken cancellationToken = default
    );

    // The accepted snapshot is checked again by op-mgmt before touching 1Password.
    Task<OpMgmtResult> CompleteRecovery(
        string id,
        string email,
        string actingUser,
        OpMgmtUserDto snapshot,
        CancellationToken cancellationToken = default
    );

    // Null when op-mgmt could not answer.
    Task<OpMgmtStatusDto?> GetStatus(CancellationToken cancellationToken = default);
}

public class OpMgmtClient : IOpMgmtClient
{
    public const string JobActor = "system:onepassword-recovery-job";

    // A completion can wait up to 30 s for a fresh TOTP window, run the completer for up to 60 s and
    // then sign op in again; op-mgmt runs begin and complete to the end within 3 minutes.
    public static readonly TimeSpan ActionTimeout = TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(15);
    public static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(30);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _httpClient;
    private readonly OpMgmtConfig _config;
    private readonly IOpMgmtTokenProvider _tokenProvider;
    private readonly ILogger<OpMgmtClient> _logger;

    public OpMgmtClient(
        HttpClient httpClient,
        OpMgmtConfig config,
        IOpMgmtTokenProvider tokenProvider,
        ILogger<OpMgmtClient> logger
    )
    {
        _httpClient = httpClient;
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _config = config;
        _tokenProvider = tokenProvider;
        _logger = logger;
    }

    public Task<OpMgmtResult> GetUserByEmail(
        string email,
        string actingUser,
        CancellationToken cancellationToken = default
    ) =>
        UserCall(
            HttpMethod.Get,
            "users/by-email/" + Uri.EscapeDataString(email),
            null,
            actingUser,
            LookupTimeout,
            cancellationToken
        );

    public Task<OpMgmtResult> GetUser(string id, string actingUser, CancellationToken cancellationToken = default) =>
        UserCall(
            HttpMethod.Get,
            "users/" + Uri.EscapeDataString(id),
            null,
            actingUser,
            LookupTimeout,
            cancellationToken
        );

    public Task<OpMgmtResult> BeginRecovery(
        string id,
        string email,
        string actingUser,
        CancellationToken cancellationToken = default
    ) =>
        UserCall(
            HttpMethod.Post,
            $"users/{Uri.EscapeDataString(id)}/recovery",
            new { email },
            actingUser,
            ActionTimeout,
            cancellationToken
        );

    public Task<OpMgmtResult> CompleteRecovery(
        string id,
        string email,
        string actingUser,
        OpMgmtUserDto snapshot,
        CancellationToken cancellationToken = default
    ) =>
        UserCall(
            HttpMethod.Post,
            $"users/{Uri.EscapeDataString(id)}/recovery/complete",
            new
            {
                email,
                snapshot.UpdatedAt,
                snapshot.LastAuthAt,
            },
            actingUser,
            ActionTimeout,
            cancellationToken
        );

    public async Task<OpMgmtStatusDto?> GetStatus(CancellationToken cancellationToken = default)
    {
        var response = await Send(
            HttpMethod.Get,
            "status",
            null,
            "system:selfservice-api",
            LookupTimeout,
            cancellationToken
        );
        if (response is not { Status: (int)HttpStatusCode.OK } ok)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<OpMgmtStatusDto>(ok.Body, JsonOptions);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "op-mgmt returned an unreadable status body");
            return null;
        }
    }

    private async Task<OpMgmtResult> UserCall(
        HttpMethod method,
        string relative,
        object? body,
        string actingUser,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        var response = await Send(method, relative, body, actingUser, timeout, cancellationToken);
        if (response is null)
        {
            return OpMgmtResult.Unavailable(0);
        }

        var (status, text, retryAfterSeconds) = response.Value;
        try
        {
            switch (status)
            {
                case >= 200
                and < 300:
                    var user = JsonSerializer.Deserialize<OpMgmtUserDto>(text, JsonOptions);
                    if (user is { Id.Length: > 0 })
                    {
                        return new OpMgmtResult(OpMgmtOutcome.Ok, status, user, State: user.State);
                    }
                    break;
                case (int)HttpStatusCode.NotFound:
                    return new OpMgmtResult(OpMgmtOutcome.NotFound, status, Reason: OpMgmtRefusal.NotFound);
                case (int)HttpStatusCode.Forbidden
                or (int)HttpStatusCode.Conflict
                or (int)HttpStatusCode.TooManyRequests:
                    var error = JsonSerializer.Deserialize<OpMgmtErrorDto>(text, JsonOptions);
                    if (error?.Reason is { Length: > 0 } reason)
                    {
                        return new OpMgmtResult(
                            OpMgmtOutcome.Refused,
                            status,
                            Reason: reason,
                            State: error.State,
                            RetryAfterSeconds: status == (int)HttpStatusCode.TooManyRequests ? retryAfterSeconds : null
                        );
                    }
                    break;
                case (int)HttpStatusCode.BadGateway:
                    var failure = JsonSerializer.Deserialize<OpMgmtErrorDto>(text, JsonOptions);
                    if (failure?.Reason == OpMgmtFailure.Completer)
                    {
                        _logger.LogWarning("op-mgmt's completer failed for {Method} {Route}", method, Route(relative));
                        return new OpMgmtResult(OpMgmtOutcome.Unavailable, status, Reason: OpMgmtFailure.Completer);
                    }
                    break;
                case (int)HttpStatusCode.ServiceUnavailable:
                    var busy = JsonSerializer.Deserialize<OpMgmtErrorDto>(text, JsonOptions);
                    if (busy?.Reason == OpMgmtRefusal.Busy)
                    {
                        return new OpMgmtResult(OpMgmtOutcome.Refused, status, Reason: OpMgmtRefusal.Busy);
                    }
                    break;
            }
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "op-mgmt returned an unreadable body with status {StatusCode}", status);
            return OpMgmtResult.Unavailable(status);
        }

        // A 403 without a reason is the token being rejected, not a protected account.
        _logger.LogWarning("op-mgmt returned {StatusCode} for {Method} {Route}", status, method, Route(relative));
        return OpMgmtResult.Unavailable(status);
    }

    // Deeper segments hold emails and 1Password user ids, which stay out of logs.
    private static string Route(string relative) => relative.Split('/', 2)[0];

    private async Task<(int Status, string Body, int? RetryAfterSeconds)?> Send(
        HttpMethod method,
        string relative,
        object? body,
        string actingUser,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        if (_config.Endpoint is null)
        {
            return null;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(LookupTimeout);
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(_config.Endpoint, "api/v1/" + relative));
            request.Headers.Add("X-Acting-User", actingUser);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            var token = await _tokenProvider.GetAccessToken(cts.Token).WaitAsync(cts.Token);
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            if (timeout != LookupTimeout)
            {
                cts.Token.ThrowIfCancellationRequested();
                cts.CancelAfter(timeout);
            }

            using var response = await _httpClient.SendAsync(request, cts.Token);
            var text = await response.Content.ReadAsStringAsync(cts.Token);
            var retryAfter = response.Headers.RetryAfter?.Delta?.TotalSeconds;
            return (
                (int)response.StatusCode,
                text,
                retryAfter is > 0 and <= int.MaxValue ? (int)retryAfter.Value : null
            );
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Failed to reach op-mgmt for {Method} {Route}", method, Route(relative));
            return null;
        }
    }
}
