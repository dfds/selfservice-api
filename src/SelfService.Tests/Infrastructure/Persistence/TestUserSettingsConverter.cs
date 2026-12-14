using System.Text.Json;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence.Converters;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestUserSettingsConverter
{
    [Theory]
    [InlineData("{\"signedUpForEvents\":true}", true)]
    [InlineData("{\"signedUpForEvents\":false}", false)]
    [InlineData("{}", false)]
    [InlineData("null", false)]
    public void canonical_preferences_round_trip(string json, bool optedIn)
    {
        var converter = new UserSettingsConverter();
        var settings = (UserSettings)converter.ConvertFromProvider(json)!;
        Assert.Equal(optedIn, settings.SignedUpForEvents);
        var saved = JsonSerializer.Deserialize<JsonElement>((string)converter.ConvertToProvider(settings)!);
        Assert.Equal(optedIn, saved.GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(saved.TryGetProperty("signedUpForDemos", out _));
    }

    [Theory]
    [InlineData("{\"signedUpForEvents\":\"yes\"}")]
    [InlineData("{\"signedUpForEvents\":null}")]
    public void malformed_stored_preferences_are_rejected(string json)
    {
        var converter = new UserSettingsConverter();
        Assert.Throws<JsonException>(() => converter.ConvertFromProvider(json));
    }
}
