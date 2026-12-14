-- 2026-12-10 12:00:00 : normalize-missing-member-status

-- Rows written before Status was mapped as a string hold the enum's number
-- (0 = NotFound, 1 = Deactivated).
UPDATE "MissingMemberRecords"
SET "Status" = CASE "Status" WHEN '0' THEN 'NotFound' WHEN '1' THEN 'Deactivated' END
WHERE "Status" IN ('0', '1');
