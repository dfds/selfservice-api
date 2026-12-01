-- Run only during the agreed no-writes cutover for this content type.
-- Keep legacy rows intact for old readers; do not resume old writers after migration.
DO $backfill$
BEGIN
    PERFORM set_config('lock_timeout', '5s', true);
    IF (SELECT COUNT(*) FROM "NewsItem" WHERE "IsHighlighted")
        + (SELECT COUNT(*) FROM "ContentItem" WHERE "IsHighlighted") > 1 THEN
        RAISE EXCEPTION 'Content backfill: multiple highlighted items';
    END IF;
    INSERT INTO "ContentItem" ("Id", "Type", "Title", "Content", "Date", "Status", "FrontpageSummary",
                               "IsHighlighted", "CreatedAt", "CreatedBy", "ModifiedAt", "ModifiedBy")
    SELECT "Id", 'News', "Title", "Body", "DueDate" AT TIME ZONE 'UTC', 'Published', "FrontpageSummary",
           "IsHighlighted", "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy",
           COALESCE("ModifiedAt", "CreatedAt") AT TIME ZONE 'UTC', "CreatedBy"
    FROM "NewsItem"
;
END;
$backfill$;
