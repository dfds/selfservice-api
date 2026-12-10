using System.Text.Json;
using System.Text.Json.Serialization;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Api;
using SelfService.Infrastructure.Api.Catalog;
using SelfService.Infrastructure.Api.Copilot;
using SelfService.Infrastructure.Api.OnePassword;

namespace SelfService.Configuration;

public static class Api
{
    public static void AddApi(this WebApplicationBuilder builder)
    {
        builder.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(x =>
            {
                x.AllowAnyOrigin();
                x.AllowAnyHeader();
                x.AllowAnyMethod();
                x.WithExposedHeaders("Retry-After");
                x.SetIsOriginAllowedToAllowWildcardSubdomains();
                x.SetIsOriginAllowed(_ => true);
            });
        });

        builder
            .Services.AddControllers(options =>
                options.Filters.Add<SelfService.Infrastructure.Api.Content.ContentHighlightConflictFilter>()
            )
            .ConfigureApiBehaviorOptions(options =>
            {
                options.SuppressModelStateInvalidFilter = true;
            })
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.Converters.Add(
                    new JsonStringEnumConverter<ContentType>(namingPolicy: null, allowIntegerValues: false)
                );
                options.JsonSerializerOptions.Converters.Add(
                    new JsonStringEnumConverter<ContentStatus>(namingPolicy: null, allowIntegerValues: false)
                );
                options.JsonSerializerOptions.Converters.Add(
                    new JsonStringEnumConverter<ContentAttachmentType>(namingPolicy: null, allowIntegerValues: false)
                );
                options.JsonSerializerOptions.Converters.Add(
                    new JsonStringEnumConverter<Application.OnePasswordIneligibility>(
                        JsonNamingPolicy.KebabCaseLower,
                        allowIntegerValues: false
                    )
                );
                options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            });

        builder.Services.AddTransient<ApiResourceFactory>();
        builder.Services.AddTransient<CatalogApiResourceFactory>();
        builder.Services.AddTransient<CopilotApiResourceFactory>();
        builder.Services.AddTransient<OnePasswordApiResourceFactory>();
    }
}
