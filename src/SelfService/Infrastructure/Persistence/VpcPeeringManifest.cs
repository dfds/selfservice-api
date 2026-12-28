namespace SelfService.Infrastructure.Persistence;

/// <summary>
/// Adds the peering block to an account's terragrunt.hcl in aws-account-manifests. Every file is
/// generated from template.hcl and ends with the closing brace of the inputs object, so the block is
/// inserted right before that brace.
/// </summary>
public static class VpcPeeringManifest
{
    public static string FlagFor(string region) => $"deploy_vpc_peering_{region.Replace('-', '_')}";

    public static bool HasPeering(string manifest, string region) => manifest.Contains(FlagFor(region));

    public static string AddPeering(string manifest, string region)
    {
        if (HasPeering(manifest, region))
        {
            throw new InvalidOperationException($"The manifest already has {FlagFor(region)}");
        }

        var closingBrace = manifest.TrimEnd().LastIndexOf('}');
        if (closingBrace < 0)
        {
            throw new InvalidOperationException("The manifest has no closing brace for its inputs");
        }

        var suffix = region.Replace('-', '_');
        var block = $$"""
              deploy_vpc_peering_{{suffix}} = true
              vpc_peering_settings_{{suffix}} = {
                "peer1" = {
                  ipam_cidr_enable        = true
                  ipam_cidr_prefix        = "24"
                  ipam_subnet_bits        = [3, 3, 3]
                }
              }
            """;

        // A blank line on both sides, like the blocks written by hand.
        return $"{manifest[..closingBrace].TrimEnd()}\n\n{block}\n\n{manifest[closingBrace..]}";
    }
}
