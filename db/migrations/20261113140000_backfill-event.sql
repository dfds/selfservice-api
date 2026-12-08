-- Run only during the agreed no-writes cutover for this content type.
-- Keep legacy rows intact for old readers; do not resume old writers after migration.
DO $backfill$
BEGIN
    PERFORM set_config('lock_timeout', '5s', true);
    IF EXISTS (SELECT 1 FROM "EventAttachment" source LEFT JOIN "Event" parent ON source."EventId" = parent."Id" WHERE parent."Id" IS NULL) THEN
        RAISE EXCEPTION 'Content backfill: orphan event attachment';
    END IF;
    INSERT INTO "ContentItem" ("Id", "Type", "Title", "Content", "Date", "Status", "FrontpageSummary",
                               "IsHighlighted", "CreatedAt", "CreatedBy", "ModifiedAt", "ModifiedBy")
    SELECT "Id", 'Event', "Title", "Description", "EventDate" AT TIME ZONE 'UTC', 'Published', NULL,
           FALSE, "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy", "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy"
    FROM "Event"
;
    INSERT INTO "ContentAttachment" ("Id", "ContentItemId", "Url", "AttachmentType", "Description", "CreatedAt")
    SELECT "Id", "EventId", "Url", "AttachmentType", "Description", "CreatedAt" AT TIME ZONE 'UTC'
    FROM "EventAttachment";
END;
$backfill$;
