using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Infrastructure.Api;

internal static class ContentCompatibilityApplication
{
    public static readonly DateTime Now = DateTime.UtcNow;

    public static ApiApplication Create(
        SelfServiceDbContext db,
        bool manage = true,
        Action<Mock<IAuthorizationService>>? configure = null
    )
    {
        var auth = new Mock<IAuthorizationService>();
        auth.Setup(x => x.CanCreateNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.CanUpdateNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.CanDeleteNewsItem(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.CanCreateEvent(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.CanUpdateEvent(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.CanDeleteEvent(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.IsAuthorizedToCreateReleaseNotes(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.IsAuthorizedToUpdateReleaseNote(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.IsAuthorizedToRemoveReleaseNote(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.IsAuthorizedToListDraftReleaseNotes(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        auth.Setup(x => x.IsAuthorizedToToggleReleaseNoteIsActive(It.IsAny<PortalUser>())).ReturnsAsync(manage);
        configure?.Invoke(auth);
        return new ApiApplication(overrideDb: true)
            .ConfigureService(services => services.AddSingleton(db))
            .ReplaceService(auth.Object)
            .ReplaceService(new SystemTime(() => Now));
    }

    public static async Task<JsonElement> ReadResponse(HttpResponseMessage response)
    {
        Assert.True(
            response.IsSuccessStatusCode,
            $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}"
        );
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static void Fields(JsonElement item, params string[] fields) =>
        Assert.Equal(fields.OrderBy(x => x), item.EnumerateObject().Select(x => x.Name).OrderBy(x => x));

    public static void Link(JsonElement resource, string name, string path, params string[] allow)
    {
        var link = resource.GetProperty("_links").GetProperty(name);
        Assert.Equal(path, new Uri(link.GetProperty("href").GetString()!).AbsolutePath);
        Assert.Equal(
            allow.OrderBy(x => x),
            link.GetProperty("allow").EnumerateArray().Select(x => x.GetString()).OrderBy(x => x)
        );
    }
}
