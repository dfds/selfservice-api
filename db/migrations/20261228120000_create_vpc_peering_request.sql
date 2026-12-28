-- 2026-12-28 12:00:00 : VPC peerings requested from the portal

CREATE TABLE IF NOT EXISTS "VpcPeeringRequest" (
    "Id" uuid PRIMARY KEY,
    "CapabilityId" varchar(255) NOT NULL,
    "AwsAccountId" uuid NOT NULL,
    -- eu-west-1 | eu-central-1
    "Region" varchar(32) NOT NULL,
    "RequestedAt" timestamp with time zone NOT NULL,
    "RequestedBy" varchar(255) NOT NULL,
    -- Requested | Completed | Failed
    "Status" varchar(32) NOT NULL,
    "CompletedAt" timestamp with time zone NULL,
    "Error" text NULL
);

CREATE INDEX IF NOT EXISTS "IX_VpcPeeringRequest_CapabilityId"
    ON "VpcPeeringRequest" ("CapabilityId");

-- One waiting or done request per region. A failed request does not block a new one.
CREATE UNIQUE INDEX IF NOT EXISTS "UX_VpcPeeringRequest_CapabilityId_Region_Active"
    ON "VpcPeeringRequest" ("CapabilityId", "Region") WHERE "Status" <> 'Failed';
