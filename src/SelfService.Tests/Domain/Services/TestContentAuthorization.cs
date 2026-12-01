using Moq;
using SelfService.Domain.Models;
using SelfService.Domain.Services;

namespace SelfService.Tests.Domain.Services;

public class TestContentAuthorization
{
    [Theory]
    [InlineData(ContentType.News, "create")]
    [InlineData(ContentType.News, "update")]
    [InlineData(ContentType.News, "delete")]
    [InlineData(ContentType.Event, "create")]
    [InlineData(ContentType.Event, "update")]
    [InlineData(ContentType.Event, "delete")]
    [InlineData(ContentType.ReleaseNote, "create")]
    [InlineData(ContentType.ReleaseNote, "update")]
    [InlineData(ContentType.ReleaseNote, "delete")]
    public async Task any_management_permission_allows_only_that_types_drafts(ContentType type, string operation)
    {
        var auth = new Mock<IAuthorizationService>();
        auth.Setup(x => x.CanCreateNewsItem(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.News && operation == "create");
        auth.Setup(x => x.CanUpdateNewsItem(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.News && operation == "update");
        auth.Setup(x => x.CanDeleteNewsItem(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.News && operation == "delete");
        auth.Setup(x => x.CanCreateEvent(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.Event && operation == "create");
        auth.Setup(x => x.CanUpdateEvent(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.Event && operation == "update");
        auth.Setup(x => x.CanDeleteEvent(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.Event && operation == "delete");
        auth.Setup(x => x.IsAuthorizedToCreateReleaseNotes(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.ReleaseNote && operation == "create");
        auth.Setup(x => x.IsAuthorizedToUpdateReleaseNote(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.ReleaseNote && operation == "update");
        auth.Setup(x => x.IsAuthorizedToRemoveReleaseNote(It.IsAny<PortalUser>()))
            .ReturnsAsync(type == ContentType.ReleaseNote && operation == "delete");
        var policy = new ContentAuthorization(auth.Object);
        var user = new PortalUser(UserId.Parse("tester@example.com"), Array.Empty<UserRole>());
        Assert.True(await policy.CanReadDraft(user, type));
        foreach (var other in Enum.GetValues<ContentType>().Where(x => x != type))
            Assert.False(await policy.CanReadDraft(user, other));
        Assert.Equal(operation == "create", await policy.CanCreate(user, type));
        Assert.Equal(operation == "update", await policy.CanUpdate(user, type));
        Assert.Equal(operation == "delete", await policy.CanDelete(user, type));
    }

    [Fact]
    public async Task legacy_release_toggle_permission_confers_only_release_draft_visibility()
    {
        var auth = new Mock<IAuthorizationService>();
        auth.Setup(x => x.IsAuthorizedToToggleReleaseNoteIsActive(It.IsAny<PortalUser>())).ReturnsAsync(true);
        var policy = new ContentAuthorization(auth.Object);
        var user = new PortalUser(UserId.Parse("tester@example.com"), Array.Empty<UserRole>());
        Assert.True(await policy.CanReadDraft(user, ContentType.ReleaseNote));
        Assert.False(await policy.CanReadDraft(user, ContentType.News));
        Assert.False(await policy.CanUpdate(user, ContentType.ReleaseNote));
    }
}
