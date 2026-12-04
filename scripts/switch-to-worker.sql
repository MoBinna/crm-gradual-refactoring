-- Prerequisites: all binaries are compatible, transport provisioned, legacy effect admission drained.
-- This switches NEW registrations only. Historical ownership is unchanged.
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 5000;
BEGIN TRANSACTION;
IF NOT EXISTS (SELECT 1 FROM dbo.crmProcessingControl WITH (UPDLOCK,HOLDLOCK) WHERE Id=1)
    THROW 51000, 'Shared processing control is missing.', 1;
UPDATE dbo.crmProcessingControl SET Owner='Worker' WHERE Id=1;
COMMIT;
