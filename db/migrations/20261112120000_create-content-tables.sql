-- Add shared content storage. Existing content tables/data remain untouched until the later migration phase.

CREATE TABLE "ContentItem" (
    "Id" UUID NOT NULL,
    "Type" TEXT NOT NULL CHECK ("Type" IN ('News', 'Event', 'ReleaseNote')),
    "Title" TEXT NOT NULL,
    "Content" TEXT NOT NULL,
    "Date" TIMESTAMPTZ NOT NULL,
    "Status" TEXT NOT NULL DEFAULT 'Draft' CHECK ("Status" IN ('Draft', 'Published')),
    "FrontpageSummary" TEXT,
    "IsHighlighted" BOOLEAN NOT NULL DEFAULT FALSE,
    "CreatedAt" TIMESTAMPTZ NOT NULL,
    "CreatedBy" TEXT NOT NULL,
    "ModifiedAt" TIMESTAMPTZ NOT NULL,
    "ModifiedBy" TEXT NOT NULL,
    CONSTRAINT "ContentItem_PK" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_ContentItem_HighlightPublished" CHECK (NOT "IsHighlighted" OR "Status" = 'Published')
);

CREATE UNIQUE INDEX "UX_ContentItem_Highlighted"
    ON "ContentItem" ("IsHighlighted") WHERE "IsHighlighted" = TRUE;
CREATE INDEX "IX_ContentItem_Type_Status_Date" ON "ContentItem" ("Type", "Status", "Date");

CREATE TABLE "ContentAttachment" (
    "Id" UUID NOT NULL,
    "ContentItemId" UUID NOT NULL,
    "Url" TEXT NOT NULL,
    "AttachmentType" TEXT NOT NULL CHECK ("AttachmentType" IN ('Document', 'Recording', 'Image', 'Other')),
    "Description" TEXT,
    "CreatedAt" TIMESTAMPTZ NOT NULL,
    CONSTRAINT "ContentAttachment_PK" PRIMARY KEY ("Id"),
    CONSTRAINT "ContentAttachment_ContentItem_FK" FOREIGN KEY ("ContentItemId")
        REFERENCES "ContentItem" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_ContentAttachment_ContentItemId" ON "ContentAttachment" ("ContentItemId");
