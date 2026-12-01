using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SelfService.Domain.Models;

namespace SelfService.Infrastructure.Persistence.Converters;

public class UserSettingsConverter : ValueConverter<UserSettings, string>
{
    public UserSettingsConverter()
        : base(ToDatabaseType, FromDatabaseType) { }

    private static readonly JsonSerializerOptions _jsonOptions = new();

    private static readonly Expression<Func<UserSettings, string>> ToDatabaseType = value =>
        JsonSerializer.Serialize(value, _jsonOptions);

    private static readonly Expression<Func<string, UserSettings>> FromDatabaseType = value => ReadSettings(value);

    private static UserSettings ReadSettings(string value)
    {
        var settings = JsonSerializer.Deserialize<UserSettings>(value, _jsonOptions) ?? new UserSettings();
        using var document = JsonDocument.Parse(value);
        var root = document.RootElement;
        if (
            root.ValueKind == JsonValueKind.Object
            && !root.TryGetProperty("signedUpForEvents", out _)
            && root.TryGetProperty("signedUpForDemos", out var legacy)
        )
        {
            if (legacy.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw new JsonException("Stored signup preference must be a boolean.");
            settings.SignedUpForEvents = legacy.GetBoolean();
        }
        return settings;
    }
}
