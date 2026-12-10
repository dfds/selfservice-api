-- 2026-11-30 12:00:00 : 1Password account recoveries started from the portal

CREATE TABLE IF NOT EXISTS "OnePasswordRecoveryRequest" (
    "Id" uuid PRIMARY KEY,
    "UserId" varchar(255) NOT NULL,
    "OnePasswordUserId" varchar(64) NOT NULL,
    "OnePasswordEmail" varchar(255) NOT NULL,
    "RequestedAt" timestamp with time zone NOT NULL,
    -- Started | Completed | Closed | Failed
    "Status" varchar(32) NOT NULL,
    "ConfirmedAt" timestamp with time zone NULL,
    -- 1Password's last_auth_at at confirmation
    "LastAuthAt" timestamp with time zone NULL,
    "CompletedBy" varchar(16) NULL,
    "Error" text NULL,
    "CompletedAt" timestamp with time zone NULL,
    "BeginUpdatedAt" timestamp with time zone NULL,
    "AcceptedUpdatedAt" timestamp with time zone NULL,
    "NextCheckAt" timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
    "CompletionAttemptId" uuid NULL,
    "CompletionLeaseUntil" timestamp with time zone NULL
);

CREATE INDEX IF NOT EXISTS "IX_OnePasswordRecoveryRequest_UserId_RequestedAt"
    ON "OnePasswordRecoveryRequest" ("UserId", "RequestedAt" DESC);

CREATE INDEX IF NOT EXISTS "IX_OnePasswordRecoveryRequest_Started"
    ON "OnePasswordRecoveryRequest" ("Status") WHERE "Status" = 'Started';

CREATE INDEX IF NOT EXISTS "IX_OnePasswordRecoveryRequest_StartedAccount"
    ON "OnePasswordRecoveryRequest" ("OnePasswordUserId") WHERE "Status" = 'Started';

CREATE INDEX IF NOT EXISTS "IX_OnePasswordRecoveryRequest_Due"
    ON "OnePasswordRecoveryRequest" ("NextCheckAt", "Id") WHERE "Status" = 'Started';
