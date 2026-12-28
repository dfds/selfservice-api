using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestVpcPeeringManifest
{
    // The shape every manifest gets from template.hcl in aws-account-manifests.
    private const string Manifest = """
        terraform {
          source = "../modules//security/org-account-context"
        }

        include {
          path = "${find_in_parent_folders("root.hcl")}"
        }

        inputs = {

          name = "dfds-foo-abcde"

          capability_id = "foo-abcde"

        }

        """;

    [Fact]
    public void adds_the_block_inside_inputs_before_the_last_brace()
    {
        var result = VpcPeeringManifest.AddPeering(Manifest, "eu-west-1");

        var expected = """
            terraform {
              source = "../modules//security/org-account-context"
            }

            include {
              path = "${find_in_parent_folders("root.hcl")}"
            }

            inputs = {

              name = "dfds-foo-abcde"

              capability_id = "foo-abcde"

              deploy_vpc_peering_eu_west_1 = true
              vpc_peering_settings_eu_west_1 = {
                "peer1" = {
                  ipam_cidr_enable        = true
                  ipam_cidr_prefix        = "24"
                  ipam_subnet_bits        = [3, 3, 3]
                }
              }

            }

            """;
        Assert.Equal(expected, result);
    }

    [Fact]
    public void uses_underscores_in_the_region_names_of_the_inputs()
    {
        var result = VpcPeeringManifest.AddPeering(Manifest, "eu-central-1");

        Assert.Contains("deploy_vpc_peering_eu_central_1 = true", result);
        Assert.Contains("vpc_peering_settings_eu_central_1 = {", result);
    }

    [Fact]
    public void a_second_region_keeps_the_first()
    {
        var withWest = VpcPeeringManifest.AddPeering(Manifest, "eu-west-1");

        var result = VpcPeeringManifest.AddPeering(withWest, "eu-central-1");

        Assert.True(VpcPeeringManifest.HasPeering(result, "eu-west-1"));
        Assert.True(VpcPeeringManifest.HasPeering(result, "eu-central-1"));
        Assert.True(
            result.IndexOf("eu_west_1", StringComparison.Ordinal)
                < result.IndexOf("eu_central_1", StringComparison.Ordinal)
        );
        Assert.EndsWith("  }\n\n}\n", result);
    }

    [Fact]
    public void refuses_a_region_that_is_already_there()
    {
        var withWest = VpcPeeringManifest.AddPeering(Manifest, "eu-west-1");

        Assert.Throws<InvalidOperationException>(() => VpcPeeringManifest.AddPeering(withWest, "eu-west-1"));
    }

    [Fact]
    public void refuses_a_manifest_without_a_closing_brace()
    {
        Assert.Throws<InvalidOperationException>(() => VpcPeeringManifest.AddPeering("inputs = ", "eu-west-1"));
    }

    [Fact]
    public void has_peering_only_matches_its_own_region()
    {
        var withWest = VpcPeeringManifest.AddPeering(Manifest, "eu-west-1");

        Assert.True(VpcPeeringManifest.HasPeering(withWest, "eu-west-1"));
        Assert.False(VpcPeeringManifest.HasPeering(withWest, "eu-central-1"));
        Assert.False(VpcPeeringManifest.HasPeering(Manifest, "eu-west-1"));
    }
}
