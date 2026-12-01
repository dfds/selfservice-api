using System.Text.Json.Serialization;

namespace SelfService.Domain.Models;

[JsonConverter(typeof(ContentTypeJsonConverter))]
public enum ContentType
{
    News,
    Event,
    ReleaseNote,
}

[JsonConverter(typeof(ContentStatusJsonConverter))]
public enum ContentStatus
{
    Draft,
    Published,
}

public class ContentTypeJsonConverter : JsonStringEnumConverter<ContentType>
{
    public ContentTypeJsonConverter()
        : base(namingPolicy: null, allowIntegerValues: false) { }
}

public class ContentStatusJsonConverter : JsonStringEnumConverter<ContentStatus>
{
    public ContentStatusJsonConverter()
        : base(namingPolicy: null, allowIntegerValues: false) { }
}
