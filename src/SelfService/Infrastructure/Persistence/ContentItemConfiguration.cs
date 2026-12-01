using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SelfService.Domain.Models;
using SelfService.Infrastructure.Persistence.Converters;

namespace SelfService.Infrastructure.Persistence;

public class ContentItemConfiguration : IEntityTypeConfiguration<ContentItem>
{
    public void Configure(EntityTypeBuilder<ContentItem> cfg)
    {
        cfg.ToTable(
            "ContentItem",
            table =>
                table.HasCheckConstraint(
                    "CK_ContentItem_HighlightPublished",
                    "NOT \"IsHighlighted\" OR \"Status\" = 'Published'"
                )
        );
        cfg.HasKey(x => x.Id);
        cfg.Property(x => x.Id).ValueGeneratedNever();
        cfg.Property(x => x.Type).HasConversion<string>().IsRequired();
        cfg.Property(x => x.Status).HasConversion<string>().IsRequired();
        cfg.Property(x => x.Title).IsRequired();
        cfg.Property(x => x.Content).IsRequired();
        cfg.Property(x => x.CreatedBy).IsRequired();
        cfg.Property(x => x.ModifiedBy).IsRequired();
        cfg.Property(x => x.Date).HasConversion<ForceUtcKind>().HasColumnType("timestamp with time zone");
        cfg.Property(x => x.CreatedAt).HasConversion<ForceUtcKind>().HasColumnType("timestamp with time zone");
        cfg.Property(x => x.ModifiedAt).HasConversion<ForceUtcKind>().HasColumnType("timestamp with time zone");
        cfg.Ignore(x => x.EffectiveFrontpageSummary);
        cfg.HasIndex(x => x.IsHighlighted)
            .IsUnique()
            .HasFilter("\"IsHighlighted\" = TRUE")
            .HasDatabaseName("UX_ContentItem_Highlighted");
        cfg.HasIndex(x => new
        {
            x.Type,
            x.Status,
            x.Date,
        });
        cfg.HasMany(x => x.Attachments).WithOne().HasForeignKey(x => x.ContentItemId).OnDelete(DeleteBehavior.Cascade);
        cfg.Navigation(x => x.Attachments).HasField("_attachments").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class ContentAttachmentConfiguration : IEntityTypeConfiguration<ContentAttachment>
{
    public void Configure(EntityTypeBuilder<ContentAttachment> cfg)
    {
        cfg.ToTable("ContentAttachment");
        cfg.HasKey(x => x.Id);
        cfg.Property(x => x.Id).ValueGeneratedNever();
        cfg.Property(x => x.Url).IsRequired();
        cfg.Property(x => x.AttachmentType).HasConversion<string>().IsRequired();
        cfg.Property(x => x.CreatedAt).HasConversion<ForceUtcKind>().HasColumnType("timestamp with time zone");
    }
}
