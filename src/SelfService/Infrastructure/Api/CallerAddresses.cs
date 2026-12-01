using System.Security.Claims;

namespace SelfService.Infrastructure.Api;

/// <summary>
/// The caller's DFDS email addresses, taken from token claims only. Features that look the caller up in
/// another system by email (copilot-insights, 1Password) use these, never an address from the request.
/// </summary>
public static class CallerAddresses
{
    // UPN and SMTP mail can differ; the other system may hold either address.
    private static readonly string[] AddressClaimTypes =
    {
        "preferred_username",
        "upn",
        ClaimTypes.Upn,
        ClaimTypes.Email,
        "email",
    };

    // Distinct DFDS addresses, normalized in claim order.
    public static IReadOnlyList<string> Of(ClaimsPrincipal principal)
    {
        var candidates = new List<string?> { principal.Identity?.Name };
        candidates.AddRange(principal.Claims.Where(c => AddressClaimTypes.Contains(c.Type)).Select(c => c.Value));

        return candidates.Select(NormalizeEmail).Where(IsDfdsTenantEmail).Distinct().Select(e => e!).ToList();
    }

    public static string? NormalizeEmail(string? email) => email?.Trim().ToLowerInvariant();

    // Uses the same tenant domains as copilot-insights.
    public static bool IsDfdsTenantEmail(string? email)
    {
        var at = email?.LastIndexOf('@') ?? -1;
        if (at <= 0)
        {
            return false;
        }

        var domain = email![(at + 1)..].ToLowerInvariant();
        return domain is "dfds.com" or "dfds.onmicrosoft.com"
            || domain.EndsWith(".dfds.com", StringComparison.Ordinal)
            || domain.EndsWith(".dfds.onmicrosoft.com", StringComparison.Ordinal);
    }

    public static bool IsServicePrincipal(ClaimsPrincipal principal) =>
        string.Equals(principal.FindFirst("idtyp")?.Value, "app", StringComparison.OrdinalIgnoreCase);
}
