-- Read-only inspection before the content backfill. Run with psql --set ON_ERROR_STOP=1.
-- Raw legacy timestamps must represent UTC; compare these ranges with known authored dates.
BEGIN TRANSACTION READ ONLY;

SELECT 'News' AS source, COUNT(*) AS items, MIN("DueDate") AS first_date, MAX("DueDate") AS last_date,
       COUNT(*) FILTER (WHERE "ModifiedAt" IS NULL) AS missing_modified_at
FROM "NewsItem"
UNION ALL
SELECT 'Event', COUNT(*), MIN("EventDate"), MAX("EventDate"), COUNT(*) FROM "Event"
UNION ALL
SELECT 'ReleaseNote', COUNT(*), MIN("ReleaseDate"), MAX("ReleaseDate"), COUNT(*) FILTER (WHERE "ModifiedAt" IS NULL)
FROM "ReleaseNote";

SELECT "Id", COUNT(*) AS source_count FROM (
    SELECT "Id" FROM "NewsItem" UNION ALL SELECT "Id" FROM "Event" UNION ALL SELECT "Id" FROM "ReleaseNote"
) sources GROUP BY "Id" HAVING COUNT(*) > 1;

SELECT source."Id" AS orphan_attachment FROM "EventAttachment" source
LEFT JOIN "Event" parent ON parent."Id" = source."EventId" WHERE parent."Id" IS NULL;

SELECT "Type" AS discarded_event_category, COUNT(*) FROM "Event" GROUP BY "Type";
SELECT COUNT(*) AS attachments FROM "EventAttachment";
SELECT "AttachmentType", COUNT(*) FROM "EventAttachment" GROUP BY "AttachmentType";
SELECT COUNT(*) FILTER (WHERE "IsActive") AS published, COUNT(*) FILTER (WHERE NOT "IsActive") AS drafts FROM "ReleaseNote";
SELECT COUNT(*) AS highlighted,
       COUNT(*) FILTER (WHERE "FrontpageSummary" IS NULL OR btrim("FrontpageSummary") = '') AS full_body_fallbacks
FROM "NewsItem" WHERE "IsHighlighted";

-- Shared tables may not exist yet when preflight runs ahead of the additive schema deployment.
DO $content_preflight$
DECLARE
    conflicts BIGINT;
BEGIN
    IF to_regclass('"ContentItem"') IS NULL THEN
        RAISE NOTICE 'Shared content tables not yet installed; source inspection complete';
    ELSE
        SELECT COUNT(*) INTO conflicts FROM "ContentItem" target JOIN (
            SELECT "Id" FROM "NewsItem" UNION ALL SELECT "Id" FROM "Event" UNION ALL SELECT "Id" FROM "ReleaseNote"
        ) source ON source."Id" = target."Id";
        RAISE NOTICE 'Target UUID collisions: % (must be zero)', conflicts;
        SELECT COUNT(*) INTO conflicts FROM "ContentAttachment" target
            JOIN "EventAttachment" source ON source."Id" = target."Id";
        RAISE NOTICE 'Target attachment collisions: % (must be zero)', conflicts;
        SELECT (SELECT COUNT(*) FROM "ContentItem" WHERE "IsHighlighted")
            + (SELECT COUNT(*) FROM "NewsItem" WHERE "IsHighlighted") INTO conflicts;
        RAISE NOTICE 'Combined highlights: % (must be at most one)', conflicts;
    END IF;
END;
$content_preflight$;
COMMIT;
