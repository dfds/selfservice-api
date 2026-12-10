using System.Text.Json;
using Dafda.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using SelfService.Configuration;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence.Converters;
using SelfService.Infrastructure.Persistence.Functions;

namespace SelfService.Infrastructure.Persistence;

public static class DependencyInjection
{
    public static void AddDatabase(this WebApplicationBuilder builder)
    {
        builder.Services.AddDbContext<SelfServiceDbContext>(options =>
        {
            options.UseNpgsql(builder.Configuration["SS_CONNECTION_STRING"]);

            if (builder.Environment.IsDevelopment())
            {
                options
                    .UseLoggerFactory(
                        LoggerFactory.Create(loggerConfig =>
                        {
                            loggerConfig
                                .AddConsole()
                                .AddFilter(DbLoggerCategory.Database.Command.Name, LogLevel.Warning);
                        })
                    )
                    .EnableSensitiveDataLogging();
            }
        });
    }
}

public class SelfServiceDbContext : DbContext
{
    // Parameterless constructor is  by EntityFramework
    public SelfServiceDbContext(DbContextOptions<SelfServiceDbContext> options)
        : base(options) { }

    public DbSet<OutboxEntry> OutboxEntries => Set<OutboxEntry>();

    public DbSet<Capability> Capabilities => Set<Capability>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<MissingMemberRecord> MissingMemberRecords => Set<MissingMemberRecord>();
    public DbSet<Favourite> Favourites => Set<Favourite>();

    public DbSet<MembershipApplication> MembershipApplications => Set<MembershipApplication>();

    public DbSet<AwsAccount> AwsAccounts => Set<AwsAccount>();

    public DbSet<AzureResource> AzureResources => Set<AzureResource>();

    public DbSet<KafkaCluster> KafkaClusters => Set<KafkaCluster>();

    public DbSet<KafkaClusterAccess> KafkaClusterAccess => Set<KafkaClusterAccess>();

    public DbSet<KafkaTopic> KafkaTopics => Set<KafkaTopic>();
    public DbSet<MessageContract> MessageContracts => Set<MessageContract>();

    public DbSet<PortalVisit> PortalVisits => Set<PortalVisit>();

    public DbSet<ServiceDescription> ServiceCatalog => Set<ServiceDescription>();

    public DbSet<ECRRepository> ECRRepositories => Set<ECRRepository>();

    public DbSet<SelfServiceJsonSchema> SelfServiceJsonSchemas => Set<SelfServiceJsonSchema>();
    public DbSet<Team> Teams => Set<Team>();
    public DbSet<TeamCapabilityLink> TeamCapabilityLinks => Set<TeamCapabilityLink>();
    public DbSet<SelfAssessment> SelfAssessments => Set<SelfAssessment>();
    public DbSet<SelfAssessmentOption> SelfAssessmentOptions => Set<SelfAssessmentOption>();
    public DbSet<ReleaseNote> ReleaseNotes => Set<ReleaseNote>();
    public DbSet<ReleaseNoteHistory> ReleaseNoteHistory => Set<ReleaseNoteHistory>();
    public DbSet<RbacPermissionGrant> RbacPermissionGrants => Set<RbacPermissionGrant>();
    public DbSet<RbacRoleGrant> RbacRoleGrants => Set<RbacRoleGrant>();
    public DbSet<RbacGroup> RbacGroups => Set<RbacGroup>();
    public DbSet<RbacGroupMember> RbacGroupMembers => Set<RbacGroupMember>();
    public DbSet<RbacRole> RbacRoles => Set<RbacRole>();
    public DbSet<RbacGrantableRole> RbacGrantableRoles => Set<RbacGrantableRole>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<EventAttachment> EventAttachments => Set<EventAttachment>();
    public DbSet<NewsItem> NewsItems => Set<NewsItem>();
    public DbSet<ContentItem> ContentItems => Set<ContentItem>();
    public DbSet<ContentAttachment> ContentAttachments => Set<ContentAttachment>();
    public DbSet<PrivateAsset> PrivateAssets => Set<PrivateAsset>();
    public DbSet<ComplianceSnapshot> ComplianceSnapshots => Set<ComplianceSnapshot>();
    public DbSet<OnePasswordRecoveryRequest> OnePasswordRecoveryRequests => Set<OnePasswordRecoveryRequest>();
    public DbSet<ComplianceDailySummary> ComplianceDailySummaries => Set<ComplianceDailySummary>();
    public DbSet<EmailCampaign> EmailCampaigns => Set<EmailCampaign>();
    public DbSet<EmailCampaignRecipientLog> EmailCampaignRecipientLogs => Set<EmailCampaignRecipientLog>();
    public DbSet<EmailCampaignExecution> EmailCampaignExecutions => Set<EmailCampaignExecution>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        configurationBuilder.Properties<DateTime>().HaveConversion<ForceUtc>();

        configurationBuilder.Properties<CapabilityId>().HaveConversion<CapabilityIdConverter>();

        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();

        configurationBuilder.Properties<MembershipId>().HaveConversion<MembershipIdConverter>();

        configurationBuilder.Properties<FavouriteId>().HaveConversion<FavouriteIdConverter>();

        configurationBuilder.Properties<AwsAccountId>().HaveConversion<AwsAccountIdConverter>();

        configurationBuilder.Properties<RealAwsAccountId>().HaveConversion<RealAwsAccountIdConverter>();

        configurationBuilder.Properties<AzureResourceId>().HaveConversion<AzureResourceIdConverter>();

        configurationBuilder.Properties<AwsRoleArn>().HaveConversion<AwsRoleArnConverter>();

        configurationBuilder.Properties<KafkaClusterId>().HaveConversion<KafkaClusterIdConverter>();

        configurationBuilder.Properties<KafkaTopicId>().HaveConversion<KafkaTopicIdConverter>();

        configurationBuilder.Properties<KafkaTopicName>().HaveConversion<KafkaTopicNameConverter>();

        configurationBuilder.Properties<KafkaTopicStatus>().HaveConversion<KafkaTopicStatusConverter>();

        configurationBuilder.Properties<MembershipApplicationId>().HaveConversion<MembershipApplicationIdConverter>();

        configurationBuilder
            .Properties<MembershipApplicationStatusOptions>()
            .HaveConversion<MembershipApplicationStatusOptionsConverter>();

        configurationBuilder.Properties<CapabilityStatusOptions>().HaveConversion<CapabilityStatusOptionsConverter>();

        configurationBuilder.Properties<KafkaTopicPartitions>().HaveConversion<KafkaTopicPartitionsConverter>();

        configurationBuilder.Properties<KafkaTopicRetention>().HaveConversion<KafkaTopicRetentionConverter>();

        configurationBuilder.Properties<MessageContractId>().HaveConversion<MessageContractIdConverter>();

        configurationBuilder.Properties<MessageType>().HaveConversion<MessageTypeConverter>();

        configurationBuilder.Properties<MessageContractExample>().HaveConversion<MessageContractExampleConverter>();

        configurationBuilder.Properties<MessageContractSchema>().HaveConversion<MessageContractSchemaConverter>();

        configurationBuilder.Properties<UserSettings>().HaveConversion<UserSettingsConverter>();

        configurationBuilder.Properties<MessageContractStatus>().HaveConversion<MessageContractStatusConverter>();

        configurationBuilder.Properties<ECRRepositoryId>().HaveConversion<ECRRepositoryIdConverter>();

        configurationBuilder.Properties<TeamId>().HaveConversion<ValueObjectGuidConverter<TeamId>>();

        configurationBuilder
            .Properties<TeamCapabilityLinkId>()
            .HaveConversion<ValueObjectGuidConverter<TeamCapabilityLinkId>>();

        configurationBuilder.Properties<SelfAssessmentId>().HaveConversion<SelfAssessmentIdConverter>();

        configurationBuilder.Properties<SelfAssessmentOptionId>().HaveConversion<SelfAssessmentOptionIdConverter>();

        configurationBuilder.Properties<ReleaseNoteId>().HaveConversion<ReleaseNoteIdConverter>();

        configurationBuilder.Properties<ReleaseNoteHistoryId>().HaveConversion<ReleaseNoteHistoryIdConverter>();

        configurationBuilder.Properties<Domain.Models.EventId>().HaveConversion<EventIdConverter>();

        configurationBuilder.Properties<EventAttachmentId>().HaveConversion<EventAttachmentIdConverter>();

        configurationBuilder.Properties<NewsItemId>().HaveConversion<NewsItemIdConverter>();
        configurationBuilder.Properties<ContentItemId>().HaveConversion<ValueObjectGuidConverter<ContentItemId>>();

        configurationBuilder.Properties<PrivateAssetId>().HaveConversion<ValueObjectGuidConverter<PrivateAssetId>>();

        configurationBuilder.Properties<EmailCampaignId>().HaveConversion<ValueObjectGuidConverter<EmailCampaignId>>();

        configurationBuilder
            .Properties<EmailCampaignRecipientLogId>()
            .HaveConversion<ValueObjectGuidConverter<EmailCampaignRecipientLogId>>();

        configurationBuilder
            .Properties<EmailCampaignExecutionId>()
            .HaveConversion<ValueObjectGuidConverter<EmailCampaignExecutionId>>();

        configurationBuilder
            .Properties<EmailCampaignStatus>()
            .HaveConversion<ValueObjectEnumConverter<EmailCampaignStatus>>();

        configurationBuilder
            .Properties<EmailCampaignScheduleType>()
            .HaveConversion<ValueObjectEnumConverter<EmailCampaignScheduleType>>();

        configurationBuilder
            .Properties<EmailCampaignTargetType>()
            .HaveConversion<ValueObjectEnumConverter<EmailCampaignTargetType>>();

        configurationBuilder
            .Properties<EmailCampaignRecipientStatus>()
            .HaveConversion<ValueObjectEnumConverter<EmailCampaignRecipientStatus>>();

        configurationBuilder
            .Properties<EmailCampaignExecutionStatus>()
            .HaveConversion<ValueObjectEnumConverter<EmailCampaignExecutionStatus>>();

        configurationBuilder
            .Properties<RbacPermissionGrantId>()
            .HaveConversion<ValueObjectGuidConverter<RbacPermissionGrantId>>();

        configurationBuilder.Properties<RbacRoleGrantId>().HaveConversion<ValueObjectGuidConverter<RbacRoleGrantId>>();

        configurationBuilder.Properties<RbacRoleId>().HaveConversion<ValueObjectGuidConverter<RbacRoleId>>();

        configurationBuilder.Properties<RbacGroupId>().HaveConversion<ValueObjectGuidConverter<RbacGroupId>>();

        configurationBuilder
            .Properties<RbacGroupMemberId>()
            .HaveConversion<ValueObjectGuidConverter<RbacGroupMemberId>>();

        configurationBuilder.Properties<RbacAccessType>().HaveConversion<RbacAccessTypeConverter>();

        configurationBuilder.Properties<RbacNamespace>().HaveConversion<RbacNamespaceConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        var castAsTextMethodInfo = typeof(Cast).GetMethod(nameof(Cast.CastAsText));

        if (castAsTextMethodInfo != null)
        {
            if (Database.IsNpgsql())
            {
                modelBuilder
                    .HasDbFunction(castAsTextMethodInfo)
                    .HasTranslation(args =>
                    {
                        var x = args;
                        var y = x.First();
                        if (y is SqlUnaryExpression expression)
                        {
                            if (expression.Operand is ColumnExpression column)
                            {
                                return new SqlFragmentExpression(
                                    $"CAST({column.TableAlias}.\"{column.Name}\" AS TEXT)"
                                );
                            }
                        }

                        return args.First();
                    });
            }
            else // if not postgres just use whatever ef gives us, hope it works out
            {
                modelBuilder.HasDbFunction(castAsTextMethodInfo).HasTranslation(args => args.First()); // Simply pass the argument through
            }
        }

        modelBuilder.Entity<OutboxEntry>(cfg =>
        {
            cfg.ToTable("_outbox");
            cfg.HasKey(x => x.MessageId);
            cfg.Property(x => x.MessageId).HasColumnName("Id");
            cfg.Property(x => x.Topic);
            cfg.Property(x => x.Key);
            cfg.Property(x => x.Payload);
            cfg.Property(x => x.OccurredUtc);
            cfg.Property(x => x.ProcessedUtc);
        });

        modelBuilder.Entity<Capability>(cfg =>
        {
            cfg.ToTable("Capability");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.Status);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.ModifiedAt);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.JsonMetadata);
            cfg.Property(x => x.JsonMetadataSchemaVersion);
            cfg.Property(x => x.RequirementScore);
        });

        modelBuilder.Entity<Member>(cfg =>
        {
            cfg.ToTable("Member");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.DisplayName);
            cfg.Property(x => x.Email);
            cfg.Property(x => x.UserSettings).HasColumnType("jsonb").HasConversion<UserSettingsConverter>();
            cfg.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            cfg.Ignore(x => x.LastSeen);
        });

        modelBuilder.Entity<MissingMemberRecord>(cfg =>
        {
            cfg.Property(x => x.Status).HasConversion<string>().HasMaxLength(50);
        });

        modelBuilder.Entity<Membership>(cfg =>
        {
            cfg.ToTable("Membership");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.UserId);
            cfg.Property(x => x.CreatedAt);
        });

        modelBuilder.Entity<Favourite>(cfg =>
        {
            cfg.ToTable("Favourite");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.UserId);
            cfg.Property(x => x.CreatedAt);
            cfg.HasIndex(x => new { x.CapabilityId, x.UserId }).IsUnique();
        });

        modelBuilder.Entity<MembershipApplication>(opt =>
        {
            opt.ToTable("MembershipApplication");
            opt.HasKey(x => x.Id);
            opt.Property(x => x.Id).ValueGeneratedNever();
            opt.Property(x => x.CapabilityId);
            opt.Property(x => x.Applicant);
            opt.Property(x => x.Status);
            opt.Property(x => x.SubmittedAt);
            opt.Property(x => x.ExpiresOn);

            opt.HasMany(x => x.Approvals)
                .WithOne()
                .HasForeignKey("MembershipApplicationId")
                .OnDelete(DeleteBehavior.Cascade);
            opt.Navigation(x => x.Approvals).AutoInclude();

            opt.Ignore(x => x.IsFinalized);
            opt.Ignore(x => x.IsCancelled);
        });

        modelBuilder.Entity<MembershipApproval>(cfg =>
        {
            cfg.ToTable("MembershipApproval");

            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.ApprovedBy);
            cfg.Property(x => x.ApprovedAt);
        });

        modelBuilder.Entity<AwsAccount>(cfg =>
        {
            cfg.ToTable("AwsAccount");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CapabilityId);
            cfg.OwnsOne(
                x => x.Registration,
                o =>
                {
                    o.Property(x => x.AccountId).HasColumnName(nameof(AwsAccountRegistration.AccountId));
                    o.Property(x => x.RoleEmail).HasColumnName(nameof(AwsAccountRegistration.RoleEmail));
                    o.Property(x => x.RegisteredAt).HasColumnName(nameof(AwsAccountRegistration.RegisteredAt));
                }
            );
            cfg.OwnsOne(
                x => x.KubernetesLink,
                o =>
                {
                    o.Property(x => x.Namespace).HasColumnName(nameof(KubernetesLink.Namespace));
                    o.Property(x => x.LinkedAt).HasColumnName(nameof(KubernetesLink.LinkedAt));
                }
            );
            cfg.Property(x => x.RequestedAt);
            cfg.Property(x => x.RequestedBy);
        });

        modelBuilder.Entity<AzureResource>(cfg =>
        {
            cfg.ToTable("AzureResource");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.RequestedAt);
            cfg.Property(x => x.RequestedBy);
        });

        modelBuilder.Entity<KafkaCluster>(cfg =>
        {
            cfg.ToTable("KafkaCluster");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.Enabled);
            cfg.Property(x => x.BootstrapServers);
            cfg.Property(x => x.SchemaRegistryUrl);
        });

        modelBuilder.Entity<KafkaClusterAccess>(cfg =>
        {
            cfg.ToTable("KafkaClusterAccess");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.KafkaClusterId);
            cfg.Property(x => x.GrantedAt);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.CreatedBy);
        });

        modelBuilder.Entity<KafkaTopic>(cfg =>
        {
            cfg.ToTable("KafkaTopic");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.KafkaClusterId);
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.Status);
            cfg.Property(x => x.Partitions);
            cfg.Property(x => x.Retention);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.ModifiedAt);
            cfg.Property(x => x.ModifiedBy);

            cfg.Ignore(x => x.IsPublic);
            cfg.Ignore(x => x.IsPrivate);
        });

        modelBuilder.Entity<MessageContract>(cfg =>
        {
            cfg.ToTable("MessageContract");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.KafkaTopicId);
            cfg.Property(x => x.MessageType);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.Example);
            cfg.Property(x => x.Schema);
            cfg.Property(x => x.Status);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.ModifiedAt);
            cfg.Property(x => x.ModifiedBy);
            cfg.Property(x => x.SchemaVersion);
        });

        modelBuilder.Entity<PortalVisit>(cfg =>
        {
            cfg.ToTable("PortalVisit");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.VisitedBy);
            cfg.Property(x => x.VisitedAt);
        });

        // ----------------------------------------------

        modelBuilder.Entity<ServiceDescription>(cfg =>
        {
            cfg.ToTable("ServiceCatalog");
        });

        modelBuilder.Entity<ECRRepository>(cfg =>
        {
            cfg.ToTable("ECRRepository");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.CreatedBy);
        });

        modelBuilder.Entity<SelfServiceJsonSchema>(cfg =>
        {
            cfg.ToTable("SelfServiceJsonSchema");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.ObjectId);
            cfg.Property(x => x.SchemaVersion);
            cfg.Property(x => x.Schema);
        });

        modelBuilder.Entity<Team>(cfg =>
        {
            cfg.ToTable("Team");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.CreatedAt);
        });

        modelBuilder.Entity<TeamCapabilityLink>(cfg =>
        {
            cfg.ToTable("TeamCapabilityLinking");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.TeamId);
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.CreatedAt);
        });

        modelBuilder.Entity<SelfAssessment>(cfg =>
        {
            cfg.ToTable("SelfAssessment");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.RequestedAt);
            cfg.Property(x => x.RequestedBy);
            cfg.Property(x => x.ShortName);
        });

        modelBuilder.Entity<SelfAssessmentOption>(cfg =>
        {
            cfg.ToTable("SelfAssessmentOption");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.ShortName);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.DocumentationUrl);
            cfg.Property(x => x.IsActive);
            cfg.Property(x => x.RequestedAt);
            cfg.Property(x => x.RequestedBy);
        });

        modelBuilder.Entity<ReleaseNote>(cfg =>
        {
            cfg.ToTable("ReleaseNote");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.Title);
            cfg.Property(x => x.ReleaseDate);
            cfg.Property(x => x.Content);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.ModifiedAt);
            cfg.Property(x => x.ModifiedBy);
            cfg.Property(x => x.IsActive);
            cfg.Property(x => x.Version);
        });

        modelBuilder.Entity<ReleaseNoteHistory>(cfg =>
        {
            cfg.ToTable("ReleaseNoteHistory");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.ReleaseNoteId);
            cfg.Property(x => x.Title);
            cfg.Property(x => x.ReleaseDate);
            cfg.Property(x => x.Content);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.ModifiedAt);
            cfg.Property(x => x.ModifiedBy);
            cfg.Property(x => x.IsActive);
            cfg.Property(x => x.Version);
        });

        modelBuilder.Entity<RbacPermissionGrant>(cfg =>
        {
            cfg.ToTable("RbacPermissionGrants");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.AssignedEntityType).HasConversion<string>();
            cfg.Property(x => x.AssignedEntityId);
            cfg.Property(x => x.Namespace);
            cfg.Property(x => x.Permission);
            cfg.Property(x => x.Type);
            cfg.Property(x => x.Resource);
        });

        modelBuilder.Entity<RbacRoleGrant>(cfg =>
        {
            cfg.ToTable("RbacRoleGrants");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.RoleId);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.AssignedEntityType).HasConversion<string>();
            ;
            cfg.Property(x => x.AssignedEntityId);
            cfg.Property(x => x.Type);
            cfg.Property(x => x.Resource);
        });

        modelBuilder.Entity<RbacRole>(cfg =>
        {
            cfg.ToTable("RbacRole");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.OwnerId);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.UpdatedAt);
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.Type);
        });

        modelBuilder.Entity<RbacGrantableRole>(cfg =>
        {
            cfg.ToTable("RbacGrantableRole");
            cfg.HasKey(x => new { x.RoleId, x.GrantableRoleId });
            cfg.Property(x => x.CreatedAt);
        });

        modelBuilder.Entity<RbacGroup>(cfg =>
        {
            cfg.ToTable("RbacGroup");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.UpdatedAt);
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Description);

            cfg.HasMany(x => x.Members).WithOne().HasForeignKey("GroupId");
            cfg.Navigation(x => x.Members).AutoInclude();
        });

        modelBuilder.Entity<RbacGroupMember>(cfg =>
        {
            cfg.ToTable("RbacGroupMember");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.GroupId);
            cfg.Property(x => x.UserId);
            cfg.Property(x => x.CreatedAt);
        });

        modelBuilder.Entity<Event>(cfg =>
        {
            cfg.ToTable("Event");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.EventDate);
            cfg.Property(x => x.Title);
            cfg.Property(x => x.Description);
            cfg.Property(x => x.Type).HasConversion<string>();
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.CreatedAt);
            cfg.Ignore(x => x.Attachments);
        });

        modelBuilder.Entity<EventAttachment>(cfg =>
        {
            cfg.ToTable("EventAttachment");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.EventId);
            cfg.Property(x => x.Url);
            cfg.Property(x => x.AttachmentType).HasConversion<string>();
            cfg.Property(x => x.Description);
            cfg.Property(x => x.CreatedAt);
        });

        modelBuilder.ApplyConfiguration(new ContentItemConfiguration());
        modelBuilder.ApplyConfiguration(new ContentAttachmentConfiguration());

        modelBuilder.Entity<NewsItem>(cfg =>
        {
            cfg.ToTable("NewsItem");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.Title);
            cfg.Property(x => x.Body);
            cfg.Property(x => x.FrontpageSummary);
            cfg.Property(x => x.DueDate);
            cfg.Property(x => x.IsHighlighted);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.CreatedAt);
            cfg.Property(x => x.ModifiedAt);
        });

        modelBuilder.Entity<PrivateAsset>(cfg =>
        {
            cfg.ToTable("PrivateAsset");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.StorageKey);
            cfg.Property(x => x.FileName);
            cfg.Property(x => x.MimeType);
            cfg.Property(x => x.SizeInBytes);
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.CreatedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.OwnerId).IsRequired();
            cfg.Property(x => x.OwnerType).HasConversion<string>().HasMaxLength(64).IsRequired();
            cfg.Property(x => x.IsInline).IsRequired();
            cfg.HasIndex(x => new
                {
                    x.OwnerType,
                    x.OwnerId,
                    x.CreatedAt,
                })
                .HasDatabaseName("IX_PrivateAsset_OwnerType_OwnerId_CreatedAt");
        });

        modelBuilder.Entity<OnePasswordRecoveryRequest>(cfg =>
        {
            cfg.ToTable("OnePasswordRecoveryRequest");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.UserId).HasMaxLength(255).IsRequired();
            cfg.Property(x => x.OnePasswordUserId).HasMaxLength(64).IsRequired();
            cfg.Property(x => x.OnePasswordEmail).HasMaxLength(255).IsRequired();
            cfg.Property(x => x.RequestedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            cfg.Property(x => x.CompletedBy).HasMaxLength(16);
            cfg.Property(x => x.Error);
            cfg.Property(x => x.CompletedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.ConfirmedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.LastAuthAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.BeginUpdatedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.AcceptedUpdatedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.NextCheckAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.CompletionLeaseUntil).HasConversion<ForceUtcKind>();
            cfg.Ignore(x => x.Confirmed);
            cfg.HasIndex(x => new { x.UserId, x.RequestedAt })
                .IsDescending(false, true)
                .HasDatabaseName("IX_OnePasswordRecoveryRequest_UserId_RequestedAt");
            cfg.HasIndex(x => x.Status)
                .HasFilter("\"Status\" = 'Started'")
                .HasDatabaseName("IX_OnePasswordRecoveryRequest_Started");
            cfg.HasIndex(x => x.OnePasswordUserId)
                .HasFilter("\"Status\" = 'Started'")
                .HasDatabaseName("IX_OnePasswordRecoveryRequest_StartedAccount");
            cfg.HasIndex(x => new { x.NextCheckAt, x.Id })
                .HasFilter("\"Status\" = 'Started'")
                .HasDatabaseName("IX_OnePasswordRecoveryRequest_Due");
        });

        modelBuilder.Entity<ComplianceSnapshot>(cfg =>
        {
            cfg.ToTable("ComplianceSnapshot");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.SnapshotDate).IsRequired();
            cfg.Property(x => x.CapturedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.CapabilityId).HasMaxLength(255).IsRequired();
            cfg.Property(x => x.CapabilityName).IsRequired();
            cfg.Property(x => x.JsonMetadata);
            cfg.Property(x => x.CostCentre);
            cfg.Property(x => x.MemberCount);
            cfg.Property(x => x.OverallStatus).HasConversion<string>().HasMaxLength(32).IsRequired();
            cfg.Property(x => x.Categories).HasColumnType("jsonb").IsRequired();
            cfg.HasIndex(x => new { x.SnapshotDate, x.CapabilityId })
                .IsUnique()
                .HasDatabaseName("ComplianceSnapshot_SnapshotDate_CapabilityId_UQ");
            cfg.HasIndex(x => new { x.CapabilityId, x.SnapshotDate })
                .HasDatabaseName("IX_ComplianceSnapshot_CapabilityId_SnapshotDate");
        });

        modelBuilder.Entity<ComplianceDailySummary>(cfg =>
        {
            cfg.ToTable("ComplianceDailySummary");
            cfg.HasKey(x => x.SnapshotDate);
            cfg.Property(x => x.SnapshotDate).ValueGeneratedNever();
            cfg.Property(x => x.CapturedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.TotalCapabilities);
            cfg.Property(x => x.FullyCompliantCapabilities);
            cfg.Property(x => x.NonCompliantCapabilities);
            cfg.Property(x => x.UnknownCapabilities);
            cfg.Property(x => x.Requirements).HasColumnType("jsonb").IsRequired();
            cfg.Property(x => x.CostCentres).HasColumnType("jsonb").IsRequired();
        });

        modelBuilder.Entity<EmailCampaign>(cfg =>
        {
            cfg.ToTable("EmailCampaign");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.Name);
            cfg.Property(x => x.Subject);
            cfg.Property(x => x.ContentJson);
            cfg.Property(x => x.ContentHtml);
            cfg.Property(x => x.AudienceJson).HasColumnType("jsonb");
            cfg.Property(x => x.RecipientFilter);
            cfg.Property(x => x.TargetType);
            cfg.Property(x => x.ScheduleType);
            cfg.Property(x => x.ScheduledAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.CronExpression);
            cfg.Property(x => x.Status);
            cfg.Property(x => x.CreatedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.CreatedBy);
            cfg.Property(x => x.ModifiedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.ModifiedBy);
            cfg.Property(x => x.SentAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.CancelledAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.IsDeleted).HasDefaultValue(false);
        });

        modelBuilder.Entity<EmailCampaignRecipientLog>(cfg =>
        {
            cfg.ToTable("EmailCampaignRecipientLog");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.EmailCampaignId);
            cfg.Property(x => x.ExecutionId);
            cfg.Property(x => x.CapabilityId);
            cfg.Property(x => x.CapabilityName);
            cfg.Property(x => x.UserId);
            cfg.Property(x => x.Email);
            cfg.Property(x => x.RenderedSubject);
            cfg.Property(x => x.RenderedHtml);
            cfg.Property(x => x.Status);
            cfg.Property(x => x.SentAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.ErrorMessage);
            cfg.Property(x => x.CreatedAt).HasConversion<ForceUtcKind>();
        });

        modelBuilder.Entity<EmailCampaignExecution>(cfg =>
        {
            cfg.ToTable("EmailCampaignExecution");
            cfg.HasKey(x => x.Id);
            cfg.Property(x => x.Id).ValueGeneratedNever();
            cfg.Property(x => x.EmailCampaignId);
            cfg.Property(x => x.ExecutedAt).HasConversion<ForceUtcKind>();
            cfg.Property(x => x.TotalRecipients);
            cfg.Property(x => x.SuccessCount);
            cfg.Property(x => x.FailureCount);
            cfg.Property(x => x.Status);
        });
    }
}
