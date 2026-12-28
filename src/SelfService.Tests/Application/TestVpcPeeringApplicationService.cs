using Microsoft.Extensions.DependencyInjection;
using Moq;
using SelfService.Application;
using SelfService.Domain;
using SelfService.Domain.Events;
using SelfService.Domain.Exceptions;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence;

namespace SelfService.Tests.Application;

public class TestVpcPeeringApplicationService
{
    private static readonly CapabilityId CapabilityId = CapabilityId.Parse("foo");
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    private class Setup : IAsyncDisposable
    {
        private readonly InMemoryDatabaseFactory _databaseFactory = new();
        public SelfServiceDbContext DbContext { get; private set; } = null!;
        public List<VPCInformation> Vpcs { get; } = new();
        public FakeManifestRepository Manifests { get; } = new();
        public VpcPeeringRequestRepository Requests { get; private set; } = null!;
        public VpcPeeringApplicationService Service { get; private set; } = null!;

        public static async Task<Setup> With(AwsAccount? account)
        {
            var setup = new Setup();
            setup.DbContext = await setup._databaseFactory.CreateSelfServiceDbContext();
            if (account is not null)
            {
                await new AwsAccountRepository(setup.DbContext).Add(account);
                await setup.DbContext.SaveChangesAsync();
            }

            var ec2 = new Mock<IAwsEC2QueriesApplicationService>();
            ec2.Setup(x => x.GetVPCsAsync(It.IsAny<string>())).ReturnsAsync(() => setup.Vpcs);

            var services = new ServiceCollection();
            services.AddSingleton<IAwsAccountManifestRepository>(setup.Manifests);

            setup.Requests = new VpcPeeringRequestRepository(setup.DbContext);
            setup.Service = new VpcPeeringApplicationService(
                new AwsAccountRepository(setup.DbContext),
                setup.Requests,
                ec2.Object,
                services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(),
                new SystemTime(() => Now)
            );
            return setup;
        }

        public async ValueTask DisposeAsync() => await _databaseFactory.DisposeAsync();
    }

    private class FakeManifestRepository : IAwsAccountManifestRepository
    {
        public List<(AwsAccountId, CapabilityId, string)> Peerings { get; } = new();

        public HashSet<string> GetAll() => new();

        public Task Add(AwsAccountManifest manifest) => Task.CompletedTask;

        public Task AddVpcPeering(AwsAccountId awsAccountId, CapabilityId capabilityId, string region)
        {
            Peerings.Add((awsAccountId, capabilityId, region));
            return Task.CompletedTask;
        }
    }

    private static AwsAccount CompletedAccount()
    {
        AwsAccount account = A.AwsAccount.WithCapabilityId(CapabilityId);
        account.RegisterRealAwsAccount(RealAwsAccountId.Parse("123456789012"), "aws@dfds.com", Now);
        account.LinkKubernetesNamespace("foo", Now);
        return account;
    }

    private static AwsAccount RegisteredButUnlinkedAccount()
    {
        AwsAccount account = A.AwsAccount.WithCapabilityId(CapabilityId);
        account.RegisterRealAwsAccount(RealAwsAccountId.Parse("123456789012"), "aws@dfds.com", Now);
        return account;
    }

    [Fact]
    public async Task stores_the_request_and_raises_the_event()
    {
        await using var setup = await Setup.With(CompletedAccount());

        var id = await setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"));
        await setup.DbContext.SaveChangesAsync();

        var request = await setup.Requests.Get(id);
        Assert.Equal(CapabilityId, request.CapabilityId);
        Assert.Equal("eu-west-1", request.Region);
        Assert.Equal(VpcPeeringRequestStatus.Requested, request.Status);
        Assert.Equal(Now, request.RequestedAt.ToUniversalTime());
        Assert.Equal("someone@dfds.com", request.RequestedBy);
        var raised = Assert.IsType<VpcPeeringRequested>(Assert.Single(request.GetEvents()));
        Assert.Equal(id.ToString(), raised.RequestId);
    }

    [Theory]
    [InlineData("us-east-1")]
    [InlineData("EU-WEST-1")]
    [InlineData("")]
    public async Task rejects_an_unsupported_region(string region)
    {
        await using var setup = await Setup.With(CompletedAccount());

        await Assert.ThrowsAsync<UnsupportedVpcPeeringRegionException>(
            () => setup.Service.RequestVpcPeering(CapabilityId, region, UserId.Parse("someone@dfds.com"))
        );
    }

    [Fact]
    public async Task rejects_a_capability_without_an_aws_account()
    {
        await using var setup = await Setup.With(null);

        await Assert.ThrowsAsync<AwsAccountNotReadyException>(
            () => setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"))
        );
    }

    [Fact]
    public async Task rejects_an_account_that_is_not_completed()
    {
        await using var setup = await Setup.With(RegisteredButUnlinkedAccount());

        await Assert.ThrowsAsync<AwsAccountNotReadyException>(
            () => setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"))
        );
    }

    [Fact]
    public async Task rejects_a_region_that_already_has_a_request()
    {
        await using var setup = await Setup.With(CompletedAccount());
        await setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"));
        await setup.DbContext.SaveChangesAsync();

        await Assert.ThrowsAsync<VpcPeeringAlreadyExistsException>(
            () => setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"))
        );
    }

    [Fact]
    public async Task allows_another_region_next_to_an_existing_request()
    {
        await using var setup = await Setup.With(CompletedAccount());
        await setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"));
        await setup.DbContext.SaveChangesAsync();

        await setup.Service.RequestVpcPeering(CapabilityId, "eu-central-1", UserId.Parse("someone@dfds.com"));
        await setup.DbContext.SaveChangesAsync();

        Assert.Equal(2, (await setup.Requests.GetBy(CapabilityId)).Count);
    }

    [Fact]
    public async Task a_failed_request_does_not_block_a_new_one()
    {
        await using var setup = await Setup.With(CompletedAccount());
        var account = CompletedAccount();
        await setup.Requests.Add(
            new VpcPeeringRequest(
                Guid.NewGuid(),
                CapabilityId,
                account.Id,
                "eu-west-1",
                Now,
                "someone@dfds.com",
                VpcPeeringRequestStatus.Failed
            )
        );
        await setup.DbContext.SaveChangesAsync();

        await setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"));
    }

    [Fact]
    public async Task rejects_a_region_that_already_has_a_peering_vpc_made_by_hand()
    {
        await using var setup = await Setup.With(CompletedAccount());
        setup.Vpcs.Add(
            new VPCInformation
            {
                VpcId = "vpc-123",
                CidrBlock = "10.226.0.0/24",
                Region = "eu-west-1",
            }
        );

        await Assert.ThrowsAsync<VpcPeeringAlreadyExistsException>(
            () => setup.Service.RequestVpcPeering(CapabilityId, "eu-west-1", UserId.Parse("someone@dfds.com"))
        );
    }

    [Fact]
    public async Task publishing_adds_the_peering_to_the_account_manifest()
    {
        await using var setup = await Setup.With(CompletedAccount());
        var id = await setup.Service.RequestVpcPeering(CapabilityId, "eu-central-1", UserId.Parse("someone@dfds.com"));
        await setup.DbContext.SaveChangesAsync();
        var request = await setup.Requests.Get(id);

        await setup.Service.PublishVpcPeeringToGit(new VpcPeeringRequested { RequestId = id.ToString() });

        Assert.Equal((request.AwsAccountId, CapabilityId, "eu-central-1"), Assert.Single(setup.Manifests.Peerings));
    }
}
