using System.Security.Claims;
using SelfService.Infrastructure.Api;

namespace SelfService.Tests.Infrastructure.Api;

public class TestCallerAddresses
{
    private static ClaimsPrincipal User(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    [Theory]
    [InlineData("a@dfds.com", true)]
    [InlineData("A@DFDS.COM", true)]
    [InlineData("a@partner.dfds.com", true)]
    [InlineData("a@dfds.onmicrosoft.com", true)]
    [InlineData("a@x.dfds.onmicrosoft.com", true)]
    [InlineData("a@notdfds.com", false)]
    [InlineData("a@dfds.com.evil.com", false)]
    [InlineData("a@gmail.com", false)]
    [InlineData("a@dfds.cloud", false)]
    [InlineData("@dfds.com", false)]
    [InlineData("dfds.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void dfds_tenant_email(string? email, bool expected)
    {
        Assert.Equal(expected, CallerAddresses.IsDfdsTenantEmail(email));
    }

    [Fact]
    public void caller_addresses_come_from_every_claim_normalized_and_distinct()
    {
        var principal = User(
            ("preferred_username", " Jane.Doe@DFDS.com "),
            ("upn", "jadoe@dfds.com"),
            (ClaimTypes.Upn, "jane.doe@dfds.com"),
            (ClaimTypes.Email, "jane@gmail.com"),
            ("email", "jane.doe@partner.dfds.com"),
            ("name", "someone-else@dfds.com")
        );

        var addresses = CallerAddresses.Of(principal);

        Assert.Equal(new[] { "jane.doe@dfds.com", "jadoe@dfds.com", "jane.doe@partner.dfds.com" }, addresses);
    }

    [Theory]
    [InlineData("app", true)]
    [InlineData("App", true)]
    [InlineData("user", false)]
    public void service_principal_is_idtyp_app(string idtyp, bool expected)
    {
        Assert.Equal(expected, CallerAddresses.IsServicePrincipal(User(("idtyp", idtyp))));
    }

    [Fact]
    public void no_idtyp_is_not_a_service_principal()
    {
        Assert.False(CallerAddresses.IsServicePrincipal(User(("preferred_username", "a@dfds.com"))));
    }
}
