using Dafda.Configuration;
using Dafda.Consuming;
using SelfService.Application;
using SelfService.Domain;
using SelfService.Domain.Events;
using SelfService.Domain.Models;
using SelfService.Domain.Policies;
using UserAction = SelfService.Domain.Events.UserAction;

namespace SelfService.Infrastructure.Messaging;

public static class ConsumerConfiguration
{
    private const string SelfServicePrefix = "cloudengineering.selfservice";
    private const string ConfluentGatewayPrefix = "cloudengineering.confluentgateway";

    public static void AddMessaging(this WebApplicationBuilder builder)
    {
        builder.Services.AddOutbox(options =>
        {
            options.WithOutboxEntryRepository<OutboxEntryRepository>();
            options
                .ForTopic($"{SelfServicePrefix}.capability")
                .Register<CapabilityCreated>(messageType: CapabilityCreated.EventType, keySelector: x => x.CapabilityId)
                .Register<CapabilityDeletionRequestSubmitted>(
                    messageType: CapabilityDeletionRequestSubmitted.EventType,
                    keySelector: x => x.CapabilityId!
                )
                .Register<CapabilityReadyForDeletion>(
                    messageType: CapabilityReadyForDeletion.EventType,
                    keySelector: x => x.CapabilityId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.awsaccount")
                .Register<AwsAccountRequested>(
                    messageType: AwsAccountRequested.EventType,
                    keySelector: x => x.AccountId!
                )
                .Register<VpcPeeringRequested>(
                    messageType: VpcPeeringRequested.EventType,
                    keySelector: x => x.RequestId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.azureresourcegroup")
                .Register<AzureResourceRequested>(
                    messageType: AzureResourceRequested.EventType,
                    keySelector: x => x.AzureResourceId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.membership")
                .Register<UserHasJoinedCapability>(
                    messageType: "user-has-joined-capability",
                    keySelector: x => x.UserId!
                )
                .Register<UserHasLeftCapability>(messageType: "user-has-left-capability", keySelector: x => x.UserId!);

            options
                .ForTopic($"{SelfServicePrefix}.kafkatopic")
                .Register<NewKafkaTopicHasBeenRequested>(
                    messageType: "topic-requested",
                    keySelector: x => x.KafkaTopicId!
                )
                .Register<KafkaTopicHasBeenDeleted>(messageType: "topic-deleted", keySelector: x => x.KafkaTopicId!);

            options
                .ForTopic($"{SelfServicePrefix}.kafkaclusteraccess")
                .Register<KafkaClusterAccessRequested>(
                    messageType: "cluster-access-requested",
                    keySelector: x => x.CapabilityId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.messagecontract")
                .Register<NewMessageContractHasBeenRequested>(
                    messageType: "message-contract-requested",
                    keySelector: x => x.MessageContractId!
                )
                .Register<NewMessageContractHasBeenProvisioned>(
                    messageType: "message-contract-provisioned",
                    keySelector: x => x.MessageContractId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.membershipapplication")
                .Register<NewMembershipApplicationHasBeenSubmitted>(
                    messageType: "membership-application-submitted",
                    keySelector: x => x.MembershipApplicationId!
                )
                .Register<MembershipApplicationHasBeenFinalized>(
                    messageType: "membership-application-finalized",
                    keySelector: x => x.MembershipApplicationId!
                )
                .Register<MembershipApplicationHasReceivedAnApproval>(
                    messageType: "membership-application-received-approval",
                    keySelector: x => x.MembershipApplicationId!
                )
                .Register<MembershipApplicationHasBeenCancelled>(
                    messageType: "membership-application-cancelled",
                    keySelector: x => x.MembershipApplicationId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.rbac")
                .Register<RbacRoleGrantCreated>(
                    messageType: RbacRoleGrantCreated.EventType,
                    keySelector: x => x.RbacRoleGrantId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.emailsend")
                .Register<EmailCampaignCreated>(
                    messageType: EmailCampaignCreated.EventType,
                    keySelector: x => x.CampaignId!
                )
                .Register<EmailCampaignSendRequested>(
                    messageType: EmailCampaignSendRequested.EventType,
                    keySelector: x => x.EmailSendId!
                );

            options
                .ForTopic($"{SelfServicePrefix}.privateasset")
                .Register<PrivateAssetRemoved>(
                    messageType: PrivateAssetRemoved.EventType,
                    keySelector: x => x.AssetId!
                );
            // NOTE: if adding new message types; add a test to SelfService.Tests/Infrastructure/Messaging/TestDafdaSerializationDeserialization.cs
        });

        builder.Services.AddConsumer(options =>
        {
            options.WithConfigurationSource(builder.Configuration);
            options.WithEnvironmentStyle("DEFAULT_KAFKA");

            var topic = builder.Configuration["SS_APISPECS_TOPIC"];
            options.RegisterMessageHandler<Placeholder, PlaceholderHandler>(topic, Placeholder.EventType);

            options
                .ForTopic($"{SelfServicePrefix}.capability")
                .RegisterMessageHandler<CapabilityCreated, CapabilityCreatedHandler>(CapabilityCreated.EventType)
                .RegisterMessageHandler<CapabilityReadyForDeletion, MarkCapabilityAsDeletedHandler>(
                    CapabilityReadyForDeletion.EventType
                );

            options
                .ForTopic($"{SelfServicePrefix}.awsaccount")
                .RegisterMessageHandler<AwsAccountRequested, AwsAccountRequestedHandler>(AwsAccountRequested.EventType)
                .RegisterMessageHandler<VpcPeeringRequested, VpcPeeringRequestedHandler>(VpcPeeringRequested.EventType);

            options
                .ForTopic($"{SelfServicePrefix}.azureresourcegroup")
                .RegisterMessageHandler<AzureResourceRequested, AzureResourceRequestedHandler>(
                    AzureResourceRequested.EventType
                );

            options
                .ForTopic($"{SelfServicePrefix}.kafkatopic")
                .Ignore("topic-requested")
                .RegisterMessageHandler<KafkaTopicHasBeenDeleted, DeleteAssociatedMessageContracts>("topic-deleted");

            options
                .ForTopic($"{SelfServicePrefix}.membershipapplication")
                .Ignore("membership-application-submitted")
                .RegisterMessageHandler<
                    MembershipApplicationHasBeenFinalized,
                    ConvertMembershipApplicationToActualMembership
                >("membership-application-finalized")
                .RegisterMessageHandler<MembershipApplicationHasReceivedAnApproval, FinalizeMembershipApplication>(
                    "membership-application-received-approval"
                )
                .RegisterMessageHandler<MembershipApplicationHasBeenCancelled, RemoveCancelledMembershipApplication>(
                    "membership-application-cancelled"
                );
            // NOTE: if adding new message types; add a test to SelfService.Tests/Infrastructure/Messaging/TestDafdaSerializationDeserialization.cs

            #region confluent gateway events

            options
                .ForTopic($"{ConfluentGatewayPrefix}.schema")
                .RegisterMessageHandler<SchemaRegistered, MarkMessageContractAsProvisioned>("schema-registered")
                .RegisterMessageHandler<SchemaRegistered, MarkMessageContractAsProvisioned>("schema_registered") // NOTE [jandr@2023-03-29]: double registration due to underscore/dash confusion - we should be using dashes
                .RegisterMessageHandler<SchemaRegistrationFailed, MarkMessageContractAsFailed>(
                    "schema-registration-failed"
                );
            options
                .ForTopic($"{ConfluentGatewayPrefix}.provisioning")
                .RegisterMessageHandler<KafkaTopicProvisioningHasBegun, UpdateKafkaTopicProvisioningProgress>(
                    "topic-provisioning-begun"
                )
                .RegisterMessageHandler<KafkaTopicProvisioningHasBegun, UpdateKafkaTopicProvisioningProgress>(
                    "topic_provisioning_begun"
                ) // NOTE [jandr@2023-03-29]: double registration due to underscore/dash confusion - we should be using dashes
                .RegisterMessageHandler<KafkaTopicProvisioningHasCompleted, UpdateKafkaTopicProvisioningProgress>(
                    "topic-provisioned"
                )
                .RegisterMessageHandler<KafkaTopicProvisioningHasCompleted, UpdateKafkaTopicProvisioningProgress>(
                    "topic_provisioned"
                ) // NOTE [jandr@2023-03-29]: double registration due to underscore/dash confusion - we should be using dashes
            ;

            options
                .ForTopic($"{ConfluentGatewayPrefix}.access")
                .RegisterMessageHandler<KafkaClusterAccessGranted, KafkaClusterAccessGrantedHandler>(
                    "cluster-access-granted"
                );
            // NOTE: if adding new message types; add a test to SelfService.Tests/Infrastructure/Messaging/TestDafdaSerializationDeserialization.cs"
            #endregion

            #region email campaign delivery status

            options
                .ForTopic($"{SelfServicePrefix}.emailsend.status")
                .RegisterMessageHandler<EmailCampaignDeliveryCompleted, EmailCampaignDeliveryHandler>(
                    EmailCampaignDeliveryCompleted.EventType
                );

            #endregion

            #region private asset cleanup

            options
                .ForTopic($"{SelfServicePrefix}.privateasset")
                .RegisterMessageHandler<PrivateAssetRemoved, PrivateAssetRemovedHandler>(PrivateAssetRemoved.EventType);

            #endregion

            builder.Services.AddProducerFor<IMessagingService, MessagingService>(opts =>
            {
                opts.WithConfigurationSource(builder.Configuration);
                opts.WithEnvironmentStyle("DEFAULT_KAFKA");

                opts.Register<UserAction>($"{SelfServicePrefix}.audit", UserAction.EventType, evt => evt.Username);
            });
        });
    }
}

public class UpdateKafkaTopicProvisioningProgress
    : IMessageHandler<KafkaTopicProvisioningHasBegun>,
        IMessageHandler<KafkaTopicProvisioningHasCompleted>
{
    private readonly ILogger<UpdateKafkaTopicProvisioningProgress> _logger;
    private readonly IKafkaTopicApplicationService _kafkaTopicApplicationService;
    private readonly IKafkaTopicRepository _kafkaTopicRepository;

    public UpdateKafkaTopicProvisioningProgress(
        ILogger<UpdateKafkaTopicProvisioningProgress> logger,
        IKafkaTopicApplicationService kafkaTopicApplicationService,
        IKafkaTopicRepository kafkaTopicRepository
    )
    {
        _logger = logger;
        _kafkaTopicApplicationService = kafkaTopicApplicationService;
        _kafkaTopicRepository = kafkaTopicRepository;
    }

    private string ChangedBy => string.Join("/", "SYSTEM", GetType().FullName);

    private async Task<KafkaTopicId?> DetermineTopicIdFrom(
        string? kafkaTopicId,
        string? kafkaTopicName,
        string? kafkaClusterId
    )
    {
        if (KafkaTopicId.TryParse(kafkaTopicId, out var topicId))
        {
            return topicId;
        }

        if (!KafkaClusterId.TryParse(kafkaClusterId, out var clusterId))
        {
            return null;
        }

        if (!KafkaTopicName.TryParse(kafkaTopicName, out var topicName))
        {
            return null;
        }

        var topic = await _kafkaTopicRepository.FindBy(topicName, clusterId);
        return topic?.Id;
    }

    public async Task Handle(KafkaTopicProvisioningHasBegun message, MessageHandlerContext context)
    {
        using var _ = _logger.BeginScope(
            "Handling {MessageType} on {ImplementationType} with {CorrelationId} and {CausationId}",
            context.MessageType,
            GetType().Name,
            context.CorrelationId,
            context.CausationId
        );

        var topicId = await DetermineTopicIdFrom(message.TopicId, message.TopicName, message.ClusterId);
        if (topicId is null)
        {
            _logger.LogError(
                "Could not determine a valid kafka topic id using provided topic id {KafkaTopicId}, topic name {KafkaTopicName} or cluster id {KafkaClusterId} - skipping message {MessageId}/{MessageType}",
                message.TopicId,
                message.TopicName,
                message.ClusterId,
                context.MessageId,
                context.MessageType
            );

            return;
        }

        await _kafkaTopicApplicationService.RegisterKafkaTopicAsInProgress(topicId, ChangedBy);
    }

    public async Task Handle(KafkaTopicProvisioningHasCompleted message, MessageHandlerContext context)
    {
        using var _ = _logger.BeginScope(
            "Handling {MessageType} on {ImplementationType} with {CorrelationId} and {CausationId}",
            context.MessageType,
            GetType().Name,
            context.CorrelationId,
            context.CausationId
        );

        var topicId = await DetermineTopicIdFrom(message.TopicId, message.TopicName, message.ClusterId);
        if (topicId is null)
        {
            _logger.LogError(
                "Could not determine a valid kafka topic id using provided topic id {KafkaTopicId}, topic name {KafkaTopicName} or cluster id {KafkaClusterId} - skipping message {MessageId}/{MessageType}",
                message.TopicId,
                message.TopicName,
                message.ClusterId,
                context.MessageId,
                context.MessageType
            );

            return;
        }

        await _kafkaTopicApplicationService.RegisterKafkaTopicAsProvisioned(topicId, ChangedBy);
    }
}

public class CapabilityCreatedHandler : IMessageHandler<CapabilityCreated>
{
    private readonly IMembershipApplicationService _membershipApplicationService;

    public CapabilityCreatedHandler(IMembershipApplicationService membershipApplicationService)
    {
        _membershipApplicationService = membershipApplicationService;
    }

    public Task Handle(CapabilityCreated message, MessageHandlerContext context)
    {
        return _membershipApplicationService.AddCreatorAsInitialMember(message.CapabilityId, message.RequestedBy);
    }
}

public class VpcPeeringRequestedHandler(IVpcPeeringApplicationService vpcPeeringApplicationService)
    : IMessageHandler<VpcPeeringRequested>
{
    public async Task Handle(VpcPeeringRequested message, MessageHandlerContext context)
    {
        if (!Guid.TryParse(message.RequestId, out _))
        {
            throw new InvalidOperationException($"Invalid VpcPeeringRequest id {message.RequestId}");
        }

        await vpcPeeringApplicationService.PublishVpcPeeringToGit(message);
    }
}

public class AwsAccountRequestedHandler : IMessageHandler<AwsAccountRequested>
{
    private readonly IAwsAccountApplicationService _awsAccountApplicationService;

    public AwsAccountRequestedHandler(IAwsAccountApplicationService awsAccountApplicationService)
    {
        _awsAccountApplicationService = awsAccountApplicationService;
    }

    public async Task Handle(AwsAccountRequested message, MessageHandlerContext context)
    {
        if (!AwsAccountId.TryParse(message.AccountId, out var id))
        {
            throw new InvalidOperationException($"Invalid AwsAccountId {message.AccountId}");
        }

        await _awsAccountApplicationService.PublishResourceManifestToGit(message);
    }
}

public class AzureResourceRequestedHandler : IMessageHandler<AzureResourceRequested>
{
    private readonly IAzureResourceApplicationService _azureResourceApplicationService;

    public AzureResourceRequestedHandler(IAzureResourceApplicationService azureResourceApplicationService)
    {
        _azureResourceApplicationService = azureResourceApplicationService;
    }

    public async Task Handle(AzureResourceRequested message, MessageHandlerContext context)
    {
        await _azureResourceApplicationService.PublishResourceManifestToGit(message);
    }
}

public class KafkaClusterAccessGrantedHandler : IMessageHandler<KafkaClusterAccessGranted>
{
    private readonly ILogger<KafkaClusterAccessGrantedHandler> _logger;
    private readonly ICapabilityApplicationService _clusterApplicationService;

    public KafkaClusterAccessGrantedHandler(
        ILogger<KafkaClusterAccessGrantedHandler> logger,
        ICapabilityApplicationService clusterApplicationService
    )
    {
        _logger = logger;
        _clusterApplicationService = clusterApplicationService;
    }

    public async Task Handle(KafkaClusterAccessGranted message, MessageHandlerContext context)
    {
        using var _ = _logger.BeginScope(
            "Handling {MessageType} on {ImplementationType} with {CorrelationId} and {CausationId}",
            context.MessageType,
            GetType().Name,
            context.CorrelationId,
            context.CausationId
        );

        if (!CapabilityId.TryParse(message.CapabilityId, out var capabilityId))
        {
            throw new InvalidOperationException($"Invalid CapabilityId {message.CapabilityId}");
        }

        if (!KafkaClusterId.TryParse(message.KafkaClusterId, out var kafkaClusterId))
        {
            throw new InvalidOperationException($"Invalid KafkaClusterId {message.KafkaClusterId}");
        }

        await _clusterApplicationService.RegisterKafkaClusterAccessGranted(capabilityId, kafkaClusterId);
    }
}
