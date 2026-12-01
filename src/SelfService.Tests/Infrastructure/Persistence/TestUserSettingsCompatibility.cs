using System.Text.Json;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence.Converters;

namespace SelfService.Tests.Infrastructure.Persistence;

public class TestUserSettingsCompatibility
{
    [Theory]
    [InlineData("{\"signedUpForDemos\":true}", true)]
    [InlineData("{\"signedUpForDemos\":false}", false)]
    [InlineData("{\"signedUpForDemos\":true,\"signedUpForEvents\":false}", false)]
    [InlineData("{\"signedUpForDemos\":false,\"signedUpForEvents\":true}", true)]
    [InlineData("{}", false)]
    [InlineData("null", false)]
    public void persisted_legacy_values_are_read_without_overriding_explicit_canonical_consent(
        string json,
        bool optedIn
    )
    {
        var converter = new UserSettingsConverter();
        var settings = (UserSettings)converter.ConvertFromProvider(json)!;
        Assert.Equal(optedIn, settings.SignedUpForEvents);
        var saved = JsonSerializer.Deserialize<JsonElement>((string)converter.ConvertToProvider(settings)!);
        Assert.Equal(optedIn, saved.GetProperty("signedUpForEvents").GetBoolean());
        Assert.False(saved.TryGetProperty("signedUpForDemos", out _));
    }

    [Theory]
    [InlineData("{\"signedUpForDemos\":\"yes\"}")]
    [InlineData("{\"signedUpForDemos\":null}")]
    [InlineData("{\"signedUpForEvents\":\"yes\"}")]
    [InlineData("{\"signedUpForEvents\":null}")]
    public void malformed_stored_preferences_are_rejected_instead_of_changing_consent(string json)
    {
        var converter = new UserSettingsConverter();
        Assert.Throws<JsonException>(() => converter.ConvertFromProvider(json));
    }
}
