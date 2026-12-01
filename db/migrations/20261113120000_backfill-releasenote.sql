-- Run only during the agreed no-writes cutover for this content type.
-- Keep legacy rows intact for old readers; do not resume old writers after migration.
DO $backfill$
BEGIN
    PERFORM set_config('lock_timeout', '5s', true);
    IF EXISTS (
        SELECT "Id" FROM (
            SELECT "Id" FROM "NewsItem" UNION ALL SELECT "Id" FROM "Event"
            UNION ALL SELECT "Id" FROM "ReleaseNote"
        ) sources GROUP BY "Id" HAVING COUNT(*) > 1
    ) THEN
        RAISE EXCEPTION 'Content backfill: duplicate source UUID across content types';
    END IF;
    IF EXISTS (SELECT 1 FROM "ContentItem" target JOIN "ReleaseNote" source ON target."Id" = source."Id") THEN
        RAISE EXCEPTION 'Content backfill: target content UUID already exists';
    END IF;
    INSERT INTO "ContentItem" ("Id", "Type", "Title", "Content", "Date", "Status", "FrontpageSummary",
                               "IsHighlighted", "CreatedAt", "CreatedBy", "ModifiedAt", "ModifiedBy")
    SELECT "Id", 'ReleaseNote', "Title", "Content", "ReleaseDate" AT TIME ZONE 'UTC',
           CASE WHEN "IsActive" THEN 'Published' ELSE 'Draft' END, NULL, FALSE,
           "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy", COALESCE("ModifiedAt", "CreatedAt") AT TIME ZONE 'UTC',
           CASE WHEN "ModifiedBy" IS NULL OR btrim("ModifiedBy") = '' THEN "CreatedBy" ELSE "ModifiedBy" END
    FROM "ReleaseNote";
END;
$backfill$;
