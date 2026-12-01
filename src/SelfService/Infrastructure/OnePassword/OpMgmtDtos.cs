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
}

public sealed class OpMgmtUserDto
{
    public string Id { get; set; } = "";
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string State { get; set; } = "";
    public string Type { get; set; } = "";
    public bool Protected { get; set; }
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
    string? State = null
)
{
    public static OpMgmtResult Unavailable(int statusCode) => new(OpMgmtOutcome.Unavailable, statusCode);
}
