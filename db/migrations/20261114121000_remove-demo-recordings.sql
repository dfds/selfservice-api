-- Current Event/content records are canonical. Do not discard an unrepresented legacy demo.
DO $retire_demo_recordings$
BEGIN
    IF EXISTS (
        SELECT 1 FROM "DemoRecording" demo
        LEFT JOIN "ContentItem" content ON content."Id" = demo."Id" AND content."Type" = 'Event'
        WHERE content."Id" IS NULL
    ) THEN
        RAISE EXCEPTION 'DemoRecording retirement: some demos have no shared Event; reconcile them before removing storage';
    END IF;

    DELETE FROM "RbacPermissionGrants"
    WHERE "Namespace" = 'system-admin'
      AND "Permission" IN ('create-demo-recording', 'update-demo-recording', 'delete-demo-recording');

    DROP TABLE "DemoRecording";
END;
$retire_demo_recordings$;
