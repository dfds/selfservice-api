-- CONTRACT PHASE: deploy only after 01-07 are fully rolled out and every consumer
-- has migrated to /content, /events/signups and signedUpForEvents.
-- Take a backup first: the historical content/history tables are intentionally discarded.
-- No CASCADE: unexpected dependencies must stop the migration rather than be removed.
DO $cleanup$
BEGIN
    PERFORM set_config('lock_timeout', '5s', true);

    IF EXISTS (
        SELECT 1 FROM "Member"
        WHERE ("UserSettings" ? 'signedUpForEvents'
               AND jsonb_typeof("UserSettings"->'signedUpForEvents') <> 'boolean')
           OR (NOT ("UserSettings" ? 'signedUpForEvents')
               AND "UserSettings" ? 'signedUpForDemos'
               AND jsonb_typeof("UserSettings"->'signedUpForDemos') <> 'boolean')
    ) THEN
        RAISE EXCEPTION 'Cannot retire legacy signup preferences: consent must be boolean';
    END IF;

    UPDATE "Member"
    SET "UserSettings" = CASE
        WHEN "UserSettings" ? 'signedUpForEvents' THEN "UserSettings" - 'signedUpForDemos'
        ELSE ("UserSettings" - 'signedUpForDemos')
            || jsonb_build_object('signedUpForEvents', "UserSettings"->'signedUpForDemos')
        END
    WHERE "UserSettings" ? 'signedUpForDemos';

    DROP TABLE "EventAttachment";
    DROP TABLE "Event";
    DROP TABLE "NewsItem";
    DROP TABLE "ReleaseNoteHistory";
    DROP TABLE "ReleaseNote";
END;
$cleanup$;
