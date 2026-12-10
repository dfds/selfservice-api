namespace SelfService.Infrastructure.OnePassword;

public sealed class OpMgmtConfig
{
    // Base URL of op-mgmt, always ending in "/". Null when unset or not an absolute URL, which turns
    // 1Password account recovery off.
    public Uri? Endpoint { get; }
    public string Scope { get; }

    public bool Enabled => Endpoint is not null;

    public OpMgmtConfig(string? endpoint, string? scope)
    {
        var raw = endpoint?.Trim() ?? "";
        if (raw.Length > 0 && !raw.EndsWith('/'))
        {
            raw += "/";
        }

        Endpoint = Uri.TryCreate(raw, UriKind.Absolute, out var uri) ? uri : null;
        Scope = scope ?? "";
    }
}
