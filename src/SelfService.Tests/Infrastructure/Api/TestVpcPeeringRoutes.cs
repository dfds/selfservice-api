using System.Net;
using System.Text;
using System.Text.Json;
using SelfService.Application;
using SelfService.Domain.Events;
using SelfService.Domain.Exceptions;
using SelfService.Domain.Models;
using SelfService.Domain.Queries;
using SelfService.Domain.Services;
using SelfService.Tests.TestDoubles;

namespace SelfService.Tests.Infrastructure.Api;

public class TestVpcPeeringRoutes
{
    private static readonly AwsAccount Account = A.AwsAccount.WithCapabilityId(CapabilityId.Parse("foo"));

    private class FakeVpcPeeringService : IVpcPeeringApplicationService
    {
        public Exception? Throws { get; init; }
        public List<(CapabilityId, string)> Requested { get; } = new();
        public FakeRequestRepository Repository { get; init; } = null!;

        public Task<Guid> RequestVpcPeering(CapabilityId capabilityId, string region, UserId requestedBy)
        {
            if (Throws is not null)
                throw Throws;

            Requested.Add((capabilityId, region));
            var request = new VpcPeeringRequest(
                Guid.NewGuid(),
                capabilityId,
                Account.Id,
                region,
                new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc),
                requestedBy
            );
            Repository.Requests.Add(request);
            return Task.FromResult(request.Id);
        }

        public Task PublishVpcPeeringToGit(VpcPeeringRequested vpcPeeringRequested) => Task.CompletedTask;
    }

    private class FakeRequestRepository : IVpcPeeringRequestRepository
    {
        public List<VpcPeeringRequest> Requests { get; } = new();

        public Task Add(VpcPeeringRequest request)
        {
            Requests.Add(request);
            return Task.CompletedTask;
        }

        public Task<VpcPeeringRequest> Get(Guid id) => Task.FromResult(Requests.Single(x => x.Id == id));

        public Task<List<VpcPeeringRequest>> GetBy(CapabilityId capabilityId) =>
            Task.FromResult(Requests.Where(x => x.CapabilityId == capabilityId).ToList());

        public Task<bool> HasActive(CapabilityId capabilityId, string region) =>
            Task.FromResult(Requests.Any(x => x.CapabilityId == capabilityId && x.Region == region));
    }

    private static (ApiApplication, FakeVpcPeeringService) NewApplication(
        bool authorized,
        Exception? throws = null,
        bool pendingDeletion = false
    )
    {
        var repository = new FakeRequestRepository();
        var service = new FakeVpcPeeringService { Throws = throws, Repository = repository };

        var application = new ApiApplication();
        application.ReplaceService<ICapabilityRepository>(new StubCapabilityRepository(A.Capability.WithId("foo")));
        application.ReplaceService<IAwsAccountRepository>(new StubAwsAccountRepository(Account));
        application.ReplaceService<IRbacPermissionGrantRepository>(new StubRbacPermissionGrantRepository());
        application.ReplaceService<IRbacRoleGrantRepository>(new StubRbacRoleGrantRepository());
        application.ReplaceService<IRbacApplicationService>(new StubRbacApplicationService(isPermitted: true));
        application.ReplaceService<IPermissionQuery>(new StubPermissionQuery());
        application.ReplaceService<IAuthorizationService>(new StubAuthorizationService(authorized));
        application.ReplaceService<IVpcPeeringApplicationService>(service);
        application.ReplaceService<IVpcPeeringRequestRepository>(repository);
        application.ReplaceService<ICapabilityDeletionStatusQuery>(
            new StubCapabilityDeletionStatusQuery(pendingDeletion)
        );
        return (application, service);
    }

    private static StringContent Body(string region) =>
        new($$"""{"region":"{{region}}"}""", Encoding.UTF8, "application/json");

    private static async Task<JsonDocument> Json(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<JsonDocument>(await response.Content.ReadAsStringAsync())!;

    [Fact]
    public async Task post_returns_the_new_request()
    {
        var (application, service) = NewApplication(authorized: true);
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.PostAsync("/capabilities/foo/awsaccount/vpc-peerings", Body("eu-west-1"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await Json(response);
        Assert.Equal("eu-west-1", document.SelectElement("/region")?.GetString());
        Assert.Equal("Requested", document.SelectElement("/status")?.GetString());
        Assert.Equal((CapabilityId.Parse("foo"), "eu-west-1"), Assert.Single(service.Requested));
    }

    [Fact]
    public async Task post_is_rejected_before_the_service_when_not_authorized()
    {
        var (application, service) = NewApplication(authorized: false);
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.PostAsync("/capabilities/foo/awsaccount/vpc-peerings", Body("eu-west-1"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(service.Requested);
    }

    [Fact]
    public async Task post_returns_bad_request_for_an_unsupported_region()
    {
        var (application, _) = NewApplication(authorized: true, new UnsupportedVpcPeeringRegionException("nope"));
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.PostAsync("/capabilities/foo/awsaccount/vpc-peerings", Body("us-east-1"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task post_returns_bad_request_without_a_region()
    {
        var (application, service) = NewApplication(authorized: true);
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.PostAsync(
            "/capabilities/foo/awsaccount/vpc-peerings",
            new StringContent("{}", Encoding.UTF8, "application/json")
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(service.Requested);
    }

    [Fact]
    public async Task post_returns_conflict_when_the_region_already_has_peering()
    {
        var (application, _) = NewApplication(authorized: true, new VpcPeeringAlreadyExistsException("exists"));
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.PostAsync("/capabilities/foo/awsaccount/vpc-peerings", Body("eu-west-1"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task post_returns_conflict_when_the_account_is_not_ready()
    {
        var (application, _) = NewApplication(authorized: true, new AwsAccountNotReadyException("not ready"));
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.PostAsync("/capabilities/foo/awsaccount/vpc-peerings", Body("eu-west-1"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task get_lists_requests_and_supported_regions()
    {
        var (application, _) = NewApplication(authorized: true);
        await using var _ = application;
        using var client = application.CreateClient();
        await client.PostAsync("/capabilities/foo/awsaccount/vpc-peerings", Body("eu-central-1"));

        var response = await client.GetAsync("/capabilities/foo/awsaccount/vpc-peerings");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await Json(response);
        var items = document.SelectElement("/items")!.Value.EnumerateArray().ToArray();
        Assert.Equal("eu-central-1", Assert.Single(items).GetProperty("region").GetString());
        var regions = document.SelectElement("/supportedRegions")!.Value.EnumerateArray().Select(x => x.GetString());
        Assert.Equal(new[] { "eu-west-1", "eu-central-1" }, regions);
    }

    [Fact]
    public async Task aws_account_has_a_vpc_peerings_link()
    {
        var (application, _) = NewApplication(authorized: true);
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.GetAsync("/capabilities/foo/awsaccount");

        var document = await Json(response);
        Assert.EndsWith(
            "/capabilities/foo/awsaccount/vpc-peerings",
            document.SelectElement("/_links/vpcPeerings/href")?.GetString()
        );
        var allow = document
            .SelectElement("/_links/vpcPeerings/allow")!
            .Value.EnumerateArray()
            .Select(x => x.GetString())
            .ToArray();
        Assert.Equal(new[] { "GET", "POST" }, allow);
    }

    [Fact]
    public async Task vpc_peerings_link_has_no_post_while_the_capability_is_pending_deletion()
    {
        var (application, _) = NewApplication(authorized: true, pendingDeletion: true);
        await using var _ = application;
        using var client = application.CreateClient();

        var response = await client.GetAsync("/capabilities/foo/awsaccount");

        var document = await Json(response);
        var allow = document
            .SelectElement("/_links/vpcPeerings/allow")!
            .Value.EnumerateArray()
            .Select(x => x.GetString())
            .ToArray();
        Assert.Equal(new[] { "GET" }, allow);
    }
}
