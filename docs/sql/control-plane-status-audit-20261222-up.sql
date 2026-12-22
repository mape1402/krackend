-- Additive SQL Server source upgrade for the identified Control Plane database.
-- Review the host mapping/migration owner before use; no historical actor backfill.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.Teams', N'U') IS NULL OR OBJECT_ID(N'dbo.OrchestrationDefinitions', N'U') IS NULL
    THROW 51000, 'Provision the existing Control Plane schema before this upgrade.', 1;
IF COL_LENGTH(N'dbo.Teams', N'StatusChangedBy') IS NULL
    ALTER TABLE dbo.Teams ADD StatusChangedBy nvarchar(128) NULL;
IF COL_LENGTH(N'dbo.Teams', N'StatusChangedOnUtc') IS NULL
    ALTER TABLE dbo.Teams ADD StatusChangedOnUtc datetime2 NULL;
IF COL_LENGTH(N'dbo.OrchestrationDefinitions', N'StatusChangedBy') IS NULL
    ALTER TABLE dbo.OrchestrationDefinitions ADD StatusChangedBy nvarchar(128) NULL;
IF COL_LENGTH(N'dbo.OrchestrationDefinitions', N'StatusChangedOnUtc') IS NULL
    ALTER TABLE dbo.OrchestrationDefinitions ADD StatusChangedOnUtc datetime2 NULL;
COMMIT TRANSACTION;
