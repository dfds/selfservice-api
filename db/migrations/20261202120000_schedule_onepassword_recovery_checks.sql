ALTER TABLE "OnePasswordRecoveryRequest"
    ADD COLUMN "BeginUpdatedAt" timestamp with time zone NULL,
    ADD COLUMN "AcceptedUpdatedAt" timestamp with time zone NULL,
    ADD COLUMN "NextCheckAt" timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP;

CREATE INDEX "IX_OnePasswordRecoveryRequest_StartedAccount"
    ON "OnePasswordRecoveryRequest" ("OnePasswordUserId") WHERE "Status" = 'Started';

CREATE INDEX "IX_OnePasswordRecoveryRequest_Due"
    ON "OnePasswordRecoveryRequest" ("NextCheckAt", "Id") WHERE "Status" = 'Started';
