-- Post-rollout cleanup only: run after old API instances retire and settings writes are quiet.
-- This is intentionally outside startup migrations so old binaries can still read their JSON key.
-- Preserve preferences and unrelated JSON settings. An existing canonical value wins.
DO $event_signups$
BEGIN
    IF EXISTS (
        SELECT 1 FROM "Member"
        WHERE ("UserSettings" ? 'signedUpForEvents' AND jsonb_typeof("UserSettings" -> 'signedUpForEvents') <> 'boolean')
           OR (NOT "UserSettings" ? 'signedUpForEvents' AND "UserSettings" ? 'signedUpForDemos'
               AND jsonb_typeof("UserSettings" -> 'signedUpForDemos') <> 'boolean')
    ) THEN
        RAISE EXCEPTION 'Event signup migration: preference values must be boolean; no preferences were changed';
    END IF;

    UPDATE "Member"
    SET "UserSettings" = CASE
        WHEN "UserSettings" ? 'signedUpForEvents' THEN "UserSettings" - 'signedUpForDemos'
        ELSE ("UserSettings" - 'signedUpForDemos')
            || jsonb_build_object('signedUpForEvents', "UserSettings" -> 'signedUpForDemos')
        END
    WHERE "UserSettings" ? 'signedUpForDemos';
END;
$event_signups$;
