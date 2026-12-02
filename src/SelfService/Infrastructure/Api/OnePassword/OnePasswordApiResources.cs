using System.Text.Json.Serialization;
using SelfService.Infrastructure.Api.Capabilities;

namespace SelfService.Infrastructure.Api.OnePassword;

public class OnePasswordAccountApiResource
{
    public string Email { get; init; } = "";
    public string Name { get; init; } = "";

    // 1Password's user state: ACTIVE, RECOVERY_STARTED, RECOVERY_ACCEPTED, SUSPENDED, ...
    public string State { get; init; } = "";
}

public class OnePasswordEligibilityApiResource
{
    public bool Eligible { get; init; }

    // Null when eligible; otherwise not-found, protected, state, cap or unavailable.
    public string? Reason { get; init; }
}

public class OnePasswordRecoveryRequestApiResource
{
    public DateTime RequestedAt { get; init; }

    // Started, Completed, Closed or Failed.
    public string Status { get; init; } = "";
    public DateTime? CompletedAt { get; init; }

    // True when the Begin response verified that the portal started the recovery.
    public bool Confirmed { get; init; }

    // A Started request in RECOVERY_STARTED older than the hinted link lifetime: the email's link may
    // no longer work.
    public bool LinkMayHaveExpired { get; init; }
}

public class OnePasswordLinks
{
    public ResourceLink Self { get; init; } = null!;

    // Present only when eligible.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResourceLink? BeginRecovery { get; init; }

    // Present only when the state is RECOVERY_ACCEPTED, the account is not protected, and the latest
    // request is Started and confirmed as this recovery's.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResourceLink? CompleteRecovery { get; init; }
}

public class OnePasswordApiResource
{
    // Null when no 1Password account matches the caller, or op-mgmt is unavailable.
    public OnePasswordAccountApiResource? Account { get; init; }
    public OnePasswordEligibilityApiResource Eligibility { get; init; } = new();
    public OnePasswordRecoveryRequestApiResource? LastRequest { get; init; }
    public bool TracksCurrentRecovery { get; init; }

    // True while op-mgmt reports its completer broken: recoveries can begin, but completion may wait
    // for Cloud Engineering.
    public bool CompletionDegraded { get; init; }

    [JsonPropertyName("_links")]
    public OnePasswordLinks Links { get; init; } = new();
}
