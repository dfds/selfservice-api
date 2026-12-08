using SelfService.Domain.Models;

namespace SelfService.Tests.Domain.Models;

public class TestContentItem
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(ContentType.News)]
    [InlineData(ContentType.Event)]
    [InlineData(ContentType.ReleaseNote)]
    public void creation_defaults_to_draft_and_initializes_audit_metadata(ContentType type)
    {
        var item = ContentItem.Create(type, "Title", "Full body", Now.AddDays(1), "creator", Now);

        Assert.Equal(type, item.Type);
        Assert.Equal(ContentStatus.Draft, item.Status);
        Assert.False(item.IsHighlighted);
        Assert.Equal("creator", item.CreatedBy);
        Assert.Equal(item.CreatedBy, item.ModifiedBy);
        Assert.Equal(Now, item.CreatedAt);
        Assert.Equal(item.CreatedAt, item.ModifiedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void highlighted_summary_falls_back_to_the_entire_current_body(string? summary)
    {
        var item = ContentItem.Create(
            ContentType.News,
            "Title",
            "<p>Entire body</p>",
            Now,
            "creator",
            Now,
            ContentStatus.Published,
            true,
            summary
        );

        Assert.Equal("<p>Entire body</p>", item.EffectiveFrontpageSummary);
        Assert.Equal(summary, item.FrontpageSummary);
        item.Update(new ContentUpdate { Content = "Changed full body" }, "editor", Now.AddMinutes(1));
        Assert.Equal("Changed full body", item.EffectiveFrontpageSummary);
        Assert.Equal(summary, item.FrontpageSummary);
    }

    [Fact]
    public void unpublishing_clears_highlight_and_preserves_creation_metadata()
    {
        var item = ContentItem.Create(
            ContentType.Event,
            "Title",
            "Body",
            Now,
            "creator",
            Now,
            ContentStatus.Published,
            true
        );

        item.Update(new ContentUpdate { Status = ContentStatus.Draft }, "editor", Now.AddMinutes(1));

        Assert.Equal(ContentStatus.Draft, item.Status);
        Assert.False(item.IsHighlighted);
        Assert.Equal("creator", item.CreatedBy);
        Assert.Equal(Now, item.CreatedAt);
        Assert.Equal("editor", item.ModifiedBy);
        Assert.Equal(Now.AddMinutes(1), item.ModifiedAt);
    }

    [Fact]
    public void invalid_update_does_not_mutate_content_or_metadata()
    {
        var item = ContentItem.Create(ContentType.News, "Title", "Body", Now, "creator", Now);

        Assert.Throws<ArgumentException>(
            () =>
                item.Update(new ContentUpdate { Title = "Changed", IsHighlighted = true }, "editor", Now.AddMinutes(1))
        );

        Assert.Equal("Title", item.Title);
        Assert.Equal("creator", item.ModifiedBy);
        Assert.False(item.IsHighlighted);
    }

    [Fact]
    public void attachments_are_reconciled_without_resetting_existing_identity_or_creation_time()
    {
        var item = ContentItem.Create(
            ContentType.Event,
            "Title",
            "Body",
            Now,
            "creator",
            Now,
            attachments: new[]
            {
                new ContentAttachmentInput(null, "https://example.com/old", ContentAttachmentType.Document, "Old"),
            }
        );
        var original = Assert.Single(item.Attachments);
        item.Update(new ContentUpdate { Title = "Changed" }, "editor", Now.AddMinutes(1));
        Assert.Single(item.Attachments);
        item.Update(
            new ContentUpdate
            {
                Attachments = new[]
                {
                    new ContentAttachmentInput(
                        original.Id,
                        "https://example.com/new",
                        ContentAttachmentType.Recording,
                        null
                    ),
                },
            },
            "editor",
            Now.AddMinutes(2)
        );
        var updated = Assert.Single(item.Attachments);
        Assert.Equal(original.Id, updated.Id);
        Assert.Equal(Now, updated.CreatedAt);
        Assert.Equal("https://example.com/new", updated.Url);
        Assert.Null(updated.Description);
        item.Update(new ContentUpdate { Attachments = Array.Empty<ContentAttachmentInput>() }, "editor", Now);
        Assert.Empty(item.Attachments);
    }

    [Fact]
    public void foreign_attachment_ids_and_invalid_urls_are_rejected_before_any_mutation()
    {
        var item = ContentItem.Create(ContentType.News, "Title", "Body", Now, "creator", Now);
        Assert.Throws<ArgumentException>(
            () =>
                item.Update(
                    new ContentUpdate
                    {
                        Title = "Changed",
                        Attachments = new[]
                        {
                            new ContentAttachmentInput(
                                Guid.NewGuid(),
                                "https://example.com",
                                ContentAttachmentType.Image,
                                null
                            ),
                        },
                    },
                    "editor",
                    Now
                )
        );
        Assert.Equal("Title", item.Title);
        Assert.Throws<ArgumentException>(
            () =>
                item.Update(
                    new ContentUpdate
                    {
                        Attachments = new[]
                        {
                            new ContentAttachmentInput(null, "javascript:alert(1)", ContentAttachmentType.Image, null),
                        },
                    },
                    "editor",
                    Now
                )
        );
        Assert.Empty(item.Attachments);
        Assert.Equal("creator", item.ModifiedBy);
    }

    [Fact]
    public void omitted_summary_is_preserved_but_explicit_null_clears_it()
    {
        var item = ContentItem.Create(
            ContentType.News,
            "Title",
            "Body",
            Now,
            "creator",
            Now,
            ContentStatus.Published,
            true,
            "Summary"
        );

        item.Update(new ContentUpdate { Title = "Changed" }, "editor", Now);
        Assert.Equal("Summary", item.FrontpageSummary);
        item.Update(new ContentUpdate { ReplaceFrontpageSummary = true }, "editor", Now);
        Assert.Null(item.FrontpageSummary);
        Assert.Equal("Body", item.EffectiveFrontpageSummary);
    }
}
