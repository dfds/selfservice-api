using System.Text.RegularExpressions;
using Amazon;
using Amazon.S3;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SelfService.Application;
using SelfService.Domain;
using SelfService.Domain.Models;
using SelfService.Domain.Queries;
using SelfService.Domain.Services;
using SelfService.Infrastructure.Api.Metrics;
using SelfService.Infrastructure.Api.Prometheus;
using SelfService.Infrastructure.Api.System;
using SelfService.Infrastructure.BackgroundJobs;
using SelfService.Infrastructure.Catalog;
using SelfService.Infrastructure.CopilotInsights;
using SelfService.Infrastructure.Kafka;
using SelfService.Infrastructure.OnePassword;
using SelfService.Infrastructure.Persistence;
using SelfService.Infrastructure.Persistence.Queries;
using SelfService.Infrastructure.Storage;
using SelfService.Infrastructure.Ticketing;

namespace SelfService.Configuration;

public static class Domain
{
    public static void AddDomain(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton(_ => SystemTime.Default);

        var aws_type = Environment.GetEnvironmentVariable("SS_AWS_TYPE");

        // application services
        builder.Services.AddTransient<ICapabilityApplicationService, CapabilityApplicationService>();
        builder.Services.AddTransient<IAwsAccountApplicationService, AwsAccountApplicationService>();
        builder.Services.AddTransient<IAzureResourceApplicationService, AzureResourceApplicationService>();
        builder.Services.AddTransient<IConfigurationLevelService, ConfigurationLevelService>();
        builder.Services.AddTransient<IMembershipApplicationService, MembershipApplicationService>();
        builder.Services.AddTransient<IKafkaTopicApplicationService, KafkaTopicApplicationService>();
        builder.Services.AddTransient<IMemberApplicationService, MemberApplicationService>();
        builder.Services.AddTransient<IPortalVisitApplicationService, PortalVisitApplicationService>();
        builder.Services.AddTransient<ITeamApplicationService, TeamApplicationService>();
        builder.Services.AddTransient<IKafkaSchemaService, KafkaSchemaService>();
        builder.Services.AddTransient<IEmailCampaignApplicationService, EmailCampaignApplicationService>();

        if (aws_type == "mock")
        {
            builder.Services.AddTransient<IAwsECRRepositoryApplicationService, AwsMockApplicationService>();
            builder.Services.AddTransient<IAwsEC2QueriesApplicationService, AwsMockApplicationService>();
            builder.Services.AddTransient<IAwsAccountManifestRepository, NoOpAwsAccountManifestRepository>();
        }
        else
        {
            builder.Services.AddTransient<IAwsECRRepositoryApplicationService, AwsEcrRepositoryApplicationService>();
            builder.Services.AddTransient<IAwsEC2QueriesApplicationService, AwsEC2QueriesApplicationService>();
            builder.Services.AddTransient<IAwsRoleManger, AwsRoleManager>();
            // aws account manifests
            builder.Services.AddTransient<AwsAccountManifestRepositoryConfig>();
            builder.Services.AddTransient<IAwsAccountManifestRepository, AwsAccountManifestRepository>();
        }

        // domain services
        builder.Services.AddTransient<IMembershipApplicationDomainService, MembershipApplicationDomainService>();
        builder.Services.AddTransient<IAuthorizationService, AuthorizationService>();
        builder.Services.AddTransient<IECRRepositoryService, ECRRepositoryService>();
        builder.Services.AddTransient<ISelfServiceJsonSchemaService, SelfServiceJsonSchemaService>();
        builder.Services.AddTransient<IEventSignupService, EventSignupService>();
        builder.Services.AddTransient<IContentService, ContentService>();
        builder.Services.AddTransient<ContentAuthorization>();
        builder.Services.AddTransient<SelfService.Infrastructure.Api.News.LegacyNewsAdapter>();
        builder.Services.AddTransient<SelfService.Infrastructure.Api.Events.LegacyEventAdapter>();
        builder.Services.AddTransient<SelfService.Infrastructure.Api.ReleaseNotes.LegacyReleaseNoteAdapter>();
        builder.Services.AddTransient<ICapabilityFilterService, CapabilityFilterService>();
        builder.Services.AddTransient<IUserFilterService, UserFilterService>();
        builder.Services.AddTransient<ITemplateRenderingService, TemplateRenderingService>();
        builder.Services.AddTransient<IPrivateAssetService, S3PrivateAssetService>();
        builder.Services.AddTransient<IPrivateAssetApplicationService, PrivateAssetApplicationService>();
        builder.Services.AddTransient<IPrivateAssetRepository, PrivateAssetRepository>();
        builder.Services.AddTransient<IComplianceSnapshotRepository, ComplianceSnapshotRepository>();
        // Note: IRequirementsMetricService is registered conditionally in RequirementsDbContext.AddRequirementsDatabase

        // domain repositories
        builder.Services.AddTransient<ICapabilityRepository, CapabilityRepository>();
        builder.Services.AddTransient<IAwsAccountRepository, AwsAccountRepository>();
        builder.Services.AddTransient<IAzureResourceRepository, AzureResourceRepository>();
        builder.Services.AddTransient<IMembershipRepository, MembershipRepository>();
        builder.Services.AddTransient<IFavouriteRepository, FavouriteRepository>();
        builder.Services.AddTransient<IMembershipApplicationRepository, MembershipApplicationRepository>();
        builder.Services.AddTransient<IKafkaClusterRepository, KafkaClusterRepository>();
        builder.Services.AddTransient<IKafkaClusterAccessRepository, KafkaClusterAccessRepository>();
        builder.Services.AddTransient<IKafkaTopicRepository, KafkaTopicRepository>();
        builder.Services.AddTransient<IMessageContractRepository, MessageContractRepository>();
        builder.Services.AddTransient<IMemberRepository, MemberRepository>();
        builder.Services.AddTransient<IMissingMemberRepository, MissingMemberRepository>();
        builder.Services.AddTransient<IPortalVisitRepository, PortalVisitRepository>();
        builder.Services.AddTransient<IECRRepositoryRepository, ECRRepositoryRepository>();
        builder.Services.AddTransient<ISelfServiceJsonSchemaRepository, SelfServiceJsonSchemaRepository>();
        builder.Services.AddTransient<ITeamRepository, TeamRepository>();
        builder.Services.AddTransient<ITeamCapabilityLinkingRepository, TeamCapabilityLinkingRepository>();
        builder.Services.AddTransient<TopVisitorsRepository>();
        builder.Services.AddTransient<ISelfAssessmentRepository, SelfAssessmentRepository>();
        builder.Services.AddTransient<ISelfAssessmentOptionRepository, SelfAssessmentOptionRepository>();
        builder.Services.AddTransient<IReleaseNoteRepository, ReleaseNoteRepository>();
        builder.Services.AddTransient<IRbacGroupRepository, RbacGroupRepository>();
        builder.Services.AddTransient<IRbacGroupMemberRepository, RbacGroupMemberRepository>();
        builder.Services.AddTransient<IRbacPermissionGrantRepository, RbacPermissionGrantRepository>();
        builder.Services.AddTransient<IRbacRoleGrantRepository, RbacRoleGrantRepository>();
        builder.Services.AddTransient<IRbacRoleRepository, RbacRoleRepository>();
        builder.Services.AddTransient<IRbacGrantableRoleRepository, RbacGrantableRoleRepository>();
        builder.Services.AddTransient<IPermissionQuery, PermissionsQuery>();
        builder.Services.AddTransient<IMemberQuery, MemberQuery>();
        builder.Services.AddTransient<IEventRepository, EventRepository>();
        builder.Services.AddTransient<IEventAttachmentRepository, EventAttachmentRepository>();
        builder.Services.AddTransient<INewsItemRepository, NewsItemRepository>();
        builder.Services.AddTransient<IContentRepository, ContentRepository>();
        builder.Services.AddTransient<IEmailCampaignRepository, EmailCampaignRepository>();
        builder.Services.AddTransient<IEmailCampaignRecipientLogRepository, EmailCampaignRecipientLogRepository>();
        builder.Services.AddTransient<IEmailCampaignExecutionRepository, EmailCampaignExecutionRepository>();
        // domain queries
        builder.Services.AddTransient<IKafkaTopicQuery, KafkaTopicQuery>();
        builder.Services.AddTransient<ICapabilityKafkaTopicsQuery, CapabilityKafkaTopicsQuery>();
        builder.Services.AddTransient<ICapabilityMembersQuery, CapabilityMembersQuery>();
        builder.Services.AddTransient<IMyCapabilitiesQuery, MyCapabilitiesQuery>();
        builder.Services.AddTransient<IMyCapabilitiesOutstandingActionsQuery, MyCapabilitiesOutstandingActionsQuery>();
        builder.Services.AddTransient<IMembershipApplicationQuery, MembershipApplicationQuery>();
        builder.Services.AddTransient<IAwsAccountIdQuery, AwsAccountIdQuery>();

        builder.Services.AddTransient<IMembershipQuery, MembershipQuery>();
        builder.Services.AddTransient<ICapabilityDeletionStatusQuery, CapabilityDeletionStatusQuery>();
        builder.Services.AddTransient<IUserEmailQuery, UserEmailQuery>();

        //builder.Services.AddTransient<MembershipQuery>();
        //builder.Services.AddScoped<IMembershipQuery, CachedMembershipQueryDecorator>(provider =>
        //{
        //    var inner = provider.GetRequiredService<MembershipQuery>();
        //    return new CachedMembershipQueryDecorator(inner);
        //});

        builder.Services.AddTransient<ICapabilityMembershipApplicationQuery, CapabilityMembershipApplicationQuery>();

        // SS_PRIVATE_ASSET_S3_URL carries both the S3 endpoint and the bucket name. Two shapes are supported:
        //  - Virtual-hosted-style, the way AWS presents a bucket, with the bucket as the left-most host label:
        //      https://my-bucket.s3.eu-west-1.amazonaws.com
        //  - Path-style, with the bucket as the first path segment (used by the local adobe/s3mock):
        //      http://s3.localhost:19090/my-bucket
        var privateAssetS3Url =
            builder.Configuration["SS_PRIVATE_ASSET_S3_URL"]
            ?? throw new InvalidOperationException("SS_PRIVATE_ASSET_S3_URL configuration is required but not set.");
        var privateAssetS3Uri = new Uri(privateAssetS3Url);

        // A virtual-hosted-style host looks like "<bucket>.s3.<region>.amazonaws.com": the first label is the
        // bucket and the remainder (starting at "s3.") is the regional endpoint. Anything else is treated as
        // path-style, where the authority is the endpoint and the bucket is the first path segment.
        var virtualHostedMatch = Regex.Match(
            privateAssetS3Uri.Host,
            @"^(?<bucket>[^.]+)\.(?<endpoint>s3[.-][^/]+)$",
            RegexOptions.IgnoreCase
        );

        string privateAssetBucket;
        string privateAssetS3ServiceUrl;
        bool privateAssetForcePathStyle;
        if (virtualHostedMatch.Success)
        {
            privateAssetBucket = virtualHostedMatch.Groups["bucket"].Value;
            var endpointAuthority = privateAssetS3Uri.IsDefaultPort
                ? virtualHostedMatch.Groups["endpoint"].Value
                : $"{virtualHostedMatch.Groups["endpoint"].Value}:{privateAssetS3Uri.Port}";
            privateAssetS3ServiceUrl = $"{privateAssetS3Uri.Scheme}://{endpointAuthority}";
            privateAssetForcePathStyle = false;
        }
        else
        {
            privateAssetBucket = privateAssetS3Uri.AbsolutePath.Trim('/');
            privateAssetS3ServiceUrl = $"{privateAssetS3Uri.Scheme}://{privateAssetS3Uri.Authority}";
            privateAssetForcePathStyle = true;
        }

        if (string.IsNullOrWhiteSpace(privateAssetBucket))
            throw new InvalidOperationException(
                "SS_PRIVATE_ASSET_S3_URL must include the bucket name, either as the host label in a "
                    + "virtual-hosted-style URL (https://my-bucket.s3.eu-west-1.amazonaws.com) or as the first "
                    + "path segment in a path-style URL (http://s3.localhost:19090/my-bucket)."
            );

        builder.Services.AddSingleton(new PrivateAssetStorageOptions { BucketName = privateAssetBucket });

        builder.Services.AddSingleton<IAmazonS3>(_ =>
        {
            var region = RegionEndpoint.GetBySystemName(
                builder.Configuration["AWS_REGION"] ?? builder.Configuration["SS_AWS_REGION"] ?? "eu-west-1"
            );

            // Path-style addressing is used when the bucket is served from the endpoint path (e.g. adobe/s3mock);
            // virtual-hosted-style is used for real AWS endpoints where the bucket lives in the host.
            // Credentials are resolved via the default AWS credential chain (IRSA in production, AWS_* env vars locally)
            // because GetPreSignedURL does not use constructor-supplied credentials.
            var config = new AmazonS3Config
            {
                ServiceURL = privateAssetS3ServiceUrl,
                ForcePathStyle = privateAssetForcePathStyle,
                // Honor the endpoint scheme so presigned URLs match it (the S3 mock serves plain HTTP).
                UseHttp = privateAssetS3Uri.Scheme == Uri.UriSchemeHttp,
                AuthenticationRegion = region.SystemName,
            };

            return new AmazonS3Client(config);
        });

        // aad-aws-sync
        builder.Services.AddTransient<IAadAwsSyncCapabilityQuery, AadAwsSyncCapabilityQuery>();

        // azure
        var azureResourceManifestEnabled = builder.Configuration["SS_ARM_ENABLED"];
        if (azureResourceManifestEnabled != null && azureResourceManifestEnabled.ToLower() == "true")
        {
            builder.Services.AddTransient<AzureResourceManifestRepositoryConfig>();
            builder.Services.AddTransient<IAzureResourceManifestRepository, AzureResourceManifestRepository>();
        }
        else
        {
            builder.Services.AddTransient<IAzureResourceManifestRepository, NoOpAzureResourceManifestRepository>();
        }

        // background jobs
        builder.Services.AddHostedService<CancelExpiredMembershipApplications>();
        builder.Services.AddHostedService<CheckMembershipDiscrepancies>();
        builder.Services.AddHostedService<RemoveDeactivatedMemberships>();
        builder.Services.AddHostedService<PortalVisitAnalyzer>();
        builder.Services.AddHostedService<ActOnPendingCapabilityDeletions>();
        builder.Services.AddHostedService<ECRRepositorySynchronizer>();
        builder.Services.AddHostedService<UpdateOutOfSyncEcrRepos>();
        builder.Services.AddHostedService<MetricsUpdater>();
        builder.Services.AddHostedService<AllCapabilitiesCostsCacheUpdater>();
        builder.Services.AddHostedService<EmailCampaignScheduler>();

        // misc
        builder.Services.AddTransient<IDbTransactionFacade, RealDbTransactionFacade>();
        builder.Services.AddTransient<
            IDeactivatedMemberCleanerApplicationService,
            DeactivatedMemberCleanerApplicationService
        >();

        builder.Services.AddSingleton<OutOfSyncECRInfo>(OutOfSyncECRInfo.createNewEmpty());
        builder.Services.AddSingleton<AllCapabilitiesCostsCache>();

        var topdeskEndpoint = new Uri(builder.Configuration["SS_TOPDESK_API_GATEWAY_ENDPOINT"] ?? "");
        var topdeskApiKey = builder.Configuration["SS_TOPDESK_API_GATEWAY_API_KEY"];
        builder.Services.AddHttpClient<ITicketingSystem, TopDesk>(client =>
        {
            client.BaseAddress = topdeskEndpoint;
            client.DefaultRequestHeaders.Add("x-api-key", topdeskApiKey);
        });

        var prometheusEndpoint = new Uri(builder.Configuration["SS_PROMETHEUS_API_ENDPOINT"] ?? "");
        builder.Services.AddHttpClient<IKafkaTopicConsumerService, PrometheusClient>(client =>
        {
            client.BaseAddress = prometheusEndpoint;
        });

        var platformDataEndpoint = new Uri(builder.Configuration["SS_PLATFORM_DATA_ENDPOINT"] ?? "");
        var dataApiKey = builder.Configuration["SS_PLATFORM_DATA_API_KEY"];
        builder.Services.AddHttpClient<IPlatformDataApiRequesterService, PlatformDataApiRequesterService>(client =>
        {
            client.BaseAddress = platformDataEndpoint;
            client.DefaultRequestHeaders.Add("x-api-key", dataApiKey);
        });

        var confluentGatewayApiEndpoint = new Uri(builder.Configuration["SS_CONFLUENT_GATEWAY_API_ENDPOINT"] ?? "");
        builder.Services.AddHttpClient<IConfluentGatewayService, ConfluentGatewayService>(client =>
        {
            client.BaseAddress = confluentGatewayApiEndpoint;
        });

        var catalogEndpoints = CatalogConfig.ParseEndpoints(builder.Configuration["SS_CATALOG_ENDPOINTS"]);
        var catalogScope = builder.Configuration["SS_CATALOG_SCOPE"];
        builder.Services.AddSingleton(new CatalogConfig(catalogEndpoints, catalogScope));
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<ICatalogTokenProvider, CatalogTokenProvider>();
        builder.Services.AddHttpClient<ICatalogClient, CatalogClient>();
        builder.Services.AddTransient<ICatalogFetcher, CatalogFetcher>();
        builder.Services.AddSingleton<CatalogSnapshotCache>();
        builder.Services.AddTransient<ICatalogApplicationService, CatalogApplicationService>();

        builder.Services.AddSingleton(
            new CopilotInsightsConfig(
                builder.Configuration["SS_COPILOT_INSIGHTS_ENDPOINT"],
                builder.Configuration["SS_COPILOT_INSIGHTS_SCOPE"]
            )
        );
        builder.Services.AddScoped<ICopilotInsightsTokenProvider, CopilotInsightsTokenProvider>();
        builder.Services.AddHttpClient<ICopilotInsightsClient, CopilotInsightsClient>();
        builder.Services.AddSingleton<CopilotInsightsCache>();
        builder.Services.AddTransient<ICopilotInsightsApplicationService, CopilotInsightsApplicationService>();

        // 1Password account recovery is off, with no /me link, 404 routes and no job, while
        // SS_OPMGMT_ENDPOINT is unset.
        var opMgmtConfig = new OpMgmtConfig(
            builder.Configuration["SS_OPMGMT_ENDPOINT"],
            builder.Configuration["SS_OPMGMT_SCOPE"]
        );
        builder.Services.AddSingleton(opMgmtConfig);
        builder.Services.AddScoped<IOpMgmtTokenProvider, OpMgmtTokenProvider>();
        builder.Services.AddHttpClient<IOpMgmtClient, OpMgmtClient>();
        builder.Services.AddSingleton<OpMgmtStatusCache>();
        builder.Services.AddTransient<IOnePasswordRecoveryRequestRepository, OnePasswordRecoveryRequestRepository>();
        builder.Services.AddTransient<IOnePasswordRecoveryApplicationService, OnePasswordRecoveryApplicationService>();
        if (opMgmtConfig.Enabled)
        {
            builder.Services.AddHostedService<CompletePendingOnePasswordRecoveries>();
        }
    }
}
