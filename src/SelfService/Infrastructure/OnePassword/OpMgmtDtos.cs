namespace SelfService.Infrastructure.OnePassword;

public static class OnePasswordUserState
{
    public const string Active = "ACTIVE";
    public const string RecoveryStarted = "RECOVERY_STARTED";
    public const string RecoveryAccepted = "RECOVERY_ACCEPTED";
}

// op-mgmt's refusal reasons. "type" (not a MEMBER) is reported to the portal as "state".
public static class OpMgmtRefusal
{
    public const string NotFound = "not-found";
    public const string Protected = "protected";
    public const string State = "state";
    public const string Type = "type";
    public const string Cap = "cap";
    public const string Changed = "changed";
    public const string Busy = "busy";
}

// The reason on a 502 whose completion ran for this user and failed. op itself answered, so other
// users' calls can still succeed.
public static class OpMgmtFailure
{
    public const string Completer = "completer";
}

public sealed class OpMgmtUserDto
{
    public string Id { get; set; } = "";
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string State { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Protected { get; set; }

    // 1Password's updated_at and last_auth_at, RFC 3339, passed through by op-mgmt. updated_at changes
    // on every recovery transition.
    public string? UpdatedAt { get; set; }
    public string? LastAuthAt { get; set; }

    public DateTime? UpdatedAtUtc => ParseUtc(UpdatedAt);
    public DateTime? LastAuthAtUtc => ParseUtc(LastAuthAt);

    public bool InRecovery => State is OnePasswordUserState.RecoveryStarted or OnePasswordUserState.RecoveryAccepted;

    private static DateTime? ParseUtc(string? value) =>
        DateTimeOffset.TryParse(
            value,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal,
            out var parsed
        )
            ? parsed.UtcDateTime
            : null;
}

public sealed class OpMgmtErrorDto
{
    public string? Error { get; set; }
    public string? Reason { get; set; }
    public string? Id { get; set; }
    public string? State { get; set; }
}

public sealed class OpMgmtStatusDto
{
    public bool CompleterHealthy { get; set; }
    public DateTime? ProbedAt { get; set; }
}

public enum OpMgmtOutcome
{
    // 2xx with a user.
    Ok,

    // 404: no such user, or the email doesn't match.
    NotFound,

    // 403, 409 or 429: op-mgmt's rules turned the request down. Reason and State say why.
    Refused,

    // No answer, a 5xx, a rejected token, or an unreadable body.
    Unavailable,
}

public sealed record OpMgmtResult(
    OpMgmtOutcome Outcome,
    int StatusCode,
    OpMgmtUserDto? User = null,
    string? Reason = null,
    string? State = null,
    int? RetryAfterSeconds = null
)
{
    public static OpMgmtResult Unavailable(int statusCode) => new(OpMgmtOutcome.Unavailable, statusCode);

    public bool CompleterFailed => Outcome == OpMgmtOutcome.Unavailable && Reason == OpMgmtFailure.Completer;
}
