-- Legacy EF writes normalize timestamps to UTC before storing timezone-less values.
-- Interpret them explicitly as UTC; do not let the migration connection's TimeZone shift dates.
-- This is a one-time migration: pgup records it in the same transaction and serializes runners.
-- Sources/history are deliberately left intact for old readers and rollback before writes resume.
DO $content_backfill$
DECLARE
    conflicting_id UUID;
    expected_items BIGINT;
    expected_attachments BIGINT;
    inserted_rows BIGINT;
BEGIN
    PERFORM set_config('lock_timeout', '5s', true);

    SELECT "Id" INTO conflicting_id
    FROM (
        SELECT "Id" FROM "NewsItem"
        UNION ALL SELECT "Id" FROM "Event"
        UNION ALL SELECT "Id" FROM "ReleaseNote"
    ) sources
    GROUP BY "Id" HAVING COUNT(*) > 1 LIMIT 1;
    IF conflicting_id IS NOT NULL THEN
        RAISE EXCEPTION 'Content backfill: duplicate source UUID % across content types', conflicting_id;
    END IF;

    SELECT target."Id" INTO conflicting_id
    FROM "ContentItem" target
    JOIN (
        SELECT "Id" FROM "NewsItem"
        UNION ALL SELECT "Id" FROM "Event"
        UNION ALL SELECT "Id" FROM "ReleaseNote"
    ) sources ON sources."Id" = target."Id" LIMIT 1;
    IF conflicting_id IS NOT NULL THEN
        RAISE EXCEPTION 'Content backfill: target content UUID % already exists; no rows were overwritten', conflicting_id;
    END IF;

    SELECT target."Id" INTO conflicting_id
    FROM "ContentAttachment" target JOIN "EventAttachment" source ON source."Id" = target."Id" LIMIT 1;
    IF conflicting_id IS NOT NULL THEN
        RAISE EXCEPTION 'Content backfill: target attachment UUID % already exists', conflicting_id;
    END IF;

    SELECT source."Id" INTO conflicting_id
    FROM "EventAttachment" source LEFT JOIN "Event" parent ON parent."Id" = source."EventId"
    WHERE parent."Id" IS NULL LIMIT 1;
    IF conflicting_id IS NOT NULL THEN
        RAISE EXCEPTION 'Content backfill: attachment % has no source Event', conflicting_id;
    END IF;

    IF (SELECT COUNT(*) FROM "NewsItem" WHERE "IsHighlighted")
        + (SELECT COUNT(*) FROM "ContentItem" WHERE "IsHighlighted") > 1 THEN
        RAISE EXCEPTION 'Content backfill: multiple highlighted items; resolve the selection explicitly before retrying';
    END IF;

    SELECT (SELECT COUNT(*) FROM "NewsItem") + (SELECT COUNT(*) FROM "Event")
        + (SELECT COUNT(*) FROM "ReleaseNote") INTO expected_items;
    SELECT COUNT(*) INTO expected_attachments FROM "EventAttachment";

    INSERT INTO "ContentItem" ("Id", "Type", "Title", "Content", "Date", "Status", "FrontpageSummary",
                               "IsHighlighted", "CreatedAt", "CreatedBy", "ModifiedAt", "ModifiedBy")
    SELECT "Id", 'News', "Title", "Body", "DueDate" AT TIME ZONE 'UTC', 'Published', "FrontpageSummary",
           "IsHighlighted", "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy",
           COALESCE("ModifiedAt", "CreatedAt") AT TIME ZONE 'UTC', "CreatedBy"
    FROM "NewsItem"
    UNION ALL
    SELECT "Id", 'Event', "Title", "Description", "EventDate" AT TIME ZONE 'UTC', 'Published', NULL,
           FALSE, "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy", "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy"
    FROM "Event"
    UNION ALL
    SELECT "Id", 'ReleaseNote', "Title", "Content", "ReleaseDate" AT TIME ZONE 'UTC',
           CASE WHEN "IsActive" THEN 'Published' ELSE 'Draft' END, NULL, FALSE,
           "CreatedAt" AT TIME ZONE 'UTC', "CreatedBy", COALESCE("ModifiedAt", "CreatedAt") AT TIME ZONE 'UTC',
           CASE WHEN "ModifiedBy" IS NULL OR btrim("ModifiedBy") = '' THEN "CreatedBy" ELSE "ModifiedBy" END
    FROM "ReleaseNote";
    GET DIAGNOSTICS inserted_rows = ROW_COUNT;
    IF inserted_rows <> expected_items THEN
        RAISE EXCEPTION 'Content backfill: content row-count mismatch';
    END IF;

    INSERT INTO "ContentAttachment" ("Id", "ContentItemId", "Url", "AttachmentType", "Description", "CreatedAt")
    SELECT "Id", "EventId", "Url", "AttachmentType", "Description", "CreatedAt" AT TIME ZONE 'UTC'
    FROM "EventAttachment";
    GET DIAGNOSTICS inserted_rows = ROW_COUNT;
    IF inserted_rows <> expected_attachments THEN
        RAISE EXCEPTION 'Content backfill: attachment row-count mismatch';
    END IF;
END;
$content_backfill$;
