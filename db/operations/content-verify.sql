-- Run immediately after backfill, before content writes resume. All mismatch/orphan counts must be zero.
-- Extra new-only content is allowed: compare the migrated source subset, not total table counts alone.
BEGIN TRANSACTION READ ONLY;

WITH expected AS (
    SELECT "Id", 'News' AS "Type", "Title", "Body" AS "Content", "DueDate" AT TIME ZONE 'UTC' AS "Date",
           'Published' AS "Status", "FrontpageSummary", "IsHighlighted", "CreatedAt" AT TIME ZONE 'UTC' AS "CreatedAt",
           "CreatedBy", COALESCE("ModifiedAt", "CreatedAt") AT TIME ZONE 'UTC' AS "ModifiedAt", "CreatedBy" AS "ModifiedBy"
    FROM "NewsItem"
    UNION ALL
    SELECT "Id", 'Event', "Title", "Description", "EventDate" AT TIME ZONE 'UTC', 'Published', NULL, FALSE,
           "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy", "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy" FROM "Event"
    UNION ALL
    SELECT "Id", 'ReleaseNote', "Title", "Content", "ReleaseDate" AT TIME ZONE 'UTC',
           CASE WHEN "IsActive" THEN 'Published' ELSE 'Draft' END, NULL, FALSE,
           "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy", COALESCE("ModifiedAt", "CreatedAt") AT TIME ZONE 'UTC',
           CASE WHEN "ModifiedBy" IS NULL OR btrim("ModifiedBy") = '' THEN "CreatedBy" ELSE "ModifiedBy" END FROM "ReleaseNote"
), missing_or_different AS (
    SELECT * FROM expected
    EXCEPT
    SELECT "Id", "Type", "Title", "Content", "Date", "Status", "FrontpageSummary", "IsHighlighted",
           "CreatedAt", "CreatedBy", "ModifiedAt", "ModifiedBy" FROM "ContentItem"
)
SELECT COUNT(*) AS content_mismatches FROM missing_or_different;

WITH missing_or_different AS (
    SELECT "Id", "EventId", "Url", "AttachmentType", "Description", "CreatedAt" AT TIME ZONE 'UTC' FROM "EventAttachment"
    EXCEPT
    SELECT "Id", "ContentItemId", "Url", "AttachmentType", "Description", "CreatedAt" FROM "ContentAttachment"
)
SELECT COUNT(*) AS attachment_mismatches FROM missing_or_different;

SELECT COUNT(*) AS orphan_attachments FROM "ContentAttachment" attachment
LEFT JOIN "ContentItem" parent ON parent."Id" = attachment."ContentItemId" WHERE parent."Id" IS NULL;
SELECT COUNT(*) AS draft_highlights FROM "ContentItem" WHERE "IsHighlighted" AND "Status" <> 'Published';
SELECT "Type", "Status", COUNT(*) AS items FROM "ContentItem" GROUP BY "Type", "Status" ORDER BY "Type", "Status";
SELECT "Id", "Type", "Date" AT TIME ZONE 'UTC' AS date_utc FROM "ContentItem" WHERE "IsHighlighted";
COMMIT;
