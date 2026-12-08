using System.Text.Json;
using SelfService.Domain.Models;
using SelfService.Tests.Builders;

namespace SelfService.Tests.Domain.Models;

public class TestPrivateAssetOwnerType
{
    [Theory]
    [InlineData("EmailCampaign")]
    [InlineData("News")]
    [InlineData("Event")]
    [InlineData("ReleaseNote")]
    public void owner_types_round_trip_as_strings_and_are_valid_asset_metadata(string name)
    {
        var ownerType = JsonSerializer.Deserialize<PrivateAssetOwnerType>($"\"{name}\"");

        var asset = new PrivateAssetBuilder().WithOwnerType(ownerType).Build();

        Assert.Equal(name, asset.OwnerType.ToString());
        Assert.Equal($"\"{name}\"", JsonSerializer.Serialize(asset.OwnerType));
    }

    [Fact]
    public void email_campaign_retains_its_existing_numeric_value()
    {
        Assert.Equal(0, (int)PrivateAssetOwnerType.EmailCampaign);
    }
}
