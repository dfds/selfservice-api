using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Moq;
using SelfService.Domain.Models;
using static SelfService.Tests.Infrastructure.Api.ContentCompatibilityApplication;

namespace SelfService.Tests.Infrastructure.Api;

public class TestDemoSignupRoutes
{
    [Fact]
    public async Task retained_signup_route_preserves_opt_ins_and_its_self_link()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        db.Members.AddRange(
            new Member(UserId.Parse("yes@example.com"), "yes@example.com", "Opted in", new UserSettings()),
            new Member(UserId.Parse("no@example.com"), "no@example.com", "Opted out", new UserSettings())
        );
        await db.SaveChangesAsync();
        var preference = "{\"signedUpForDemos\":true}";
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Member\" SET \"UserSettings\" = {preference} WHERE \"Id\" = 'yes@example.com'"
        );
        db.ChangeTracker.Clear();
        await using var app = Create(
            db,
            configure: auth =>
                auth.Setup(x => x.CanSynchronizeAwsECRAndDatabaseECR(It.IsAny<PortalUser>())).ReturnsAsync(true)
        );
        using var client = app.CreateClient();

        var body = await ReadResponse(await client.GetAsync("/demos/signups"));

        var member = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal("yes@example.com", member.GetProperty("email").GetString());
        Assert.Equal("Opted in", member.GetProperty("name").GetString());
        Link(body, "self", "/demos/signups", "GET");
    }

    [Fact]
    public async Task editing_events_does_not_grant_access_to_signup_email_addresses()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db, manage: true);
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/demos/signups")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/demos/signups")).StatusCode);
    }

    [Fact]
    public async Task unused_demo_recording_crud_routes_remain_retired()
    {
        await using var factory = new InMemoryDatabaseFactory();
        var db = await factory.CreateSelfServiceDbContext();
        await using var app = Create(db);
        using var client = app.CreateClient();
        var id = Guid.NewGuid();
        foreach (
            var (method, path) in new[]
            {
                ("GET", "/demos"),
                ("POST", "/demos"),
                ("GET", $"/demos/{id}"),
                ("POST", $"/demos/{id}"),
                ("DELETE", $"/demos/{id}"),
            }
        )
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), path);
            if (method == "POST")
                request.Content = JsonContent.Create(new { });
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(request)).StatusCode);
        }
    }
}
