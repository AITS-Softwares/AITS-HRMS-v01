/* Read-only schema and reconciliation validation. */
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Missing TABLE (Item nvarchar(300) NOT NULL);

IF OBJECT_ID(N'dbo.CompanyTrials', N'U') IS NULL INSERT @Missing VALUES (N'dbo.CompanyTrials');
IF OBJECT_ID(N'dbo.PlatformSettings', N'U') IS NULL INSERT @Missing VALUES (N'dbo.PlatformSettings');
IF OBJECT_ID(N'dbo.PendingCompanySignups', N'U') IS NULL INSERT @Missing VALUES (N'dbo.PendingCompanySignups');
IF OBJECT_ID(N'dbo.PlatformAdmins', N'U') IS NULL INSERT @Missing VALUES (N'dbo.PlatformAdmins');
IF OBJECT_ID(N'dbo.PlatformAudit', N'U') IS NULL INSERT @Missing VALUES (N'dbo.PlatformAudit');
IF OBJECT_ID(N'dbo.UpgradeRequests', N'U') IS NULL INSERT @Missing VALUES (N'dbo.UpgradeRequests');
IF OBJECT_ID(N'dbo.PlatformErpNextGstSettings', N'U') IS NULL INSERT @Missing VALUES (N'dbo.PlatformErpNextGstSettings');
IF OBJECT_ID(N'dbo.CompanyErpMappings', N'U') IS NULL INSERT @Missing VALUES (N'dbo.CompanyErpMappings');

IF COL_LENGTH(N'dbo.Companies', N'PlatformRevision') IS NULL INSERT @Missing VALUES (N'dbo.Companies.PlatformRevision');
IF COL_LENGTH(N'dbo.Companies', N'AuthorizationRevision') IS NULL INSERT @Missing VALUES (N'dbo.Companies.AuthorizationRevision');
IF COL_LENGTH(N'dbo.ErpNextApiConfigurations', N'CompanyId') IS NULL INSERT @Missing VALUES (N'dbo.ErpNextApiConfigurations.CompanyId');
IF COL_LENGTH(N'dbo.ErpNextApiConfigurations', N'ConfigurationRevision') IS NULL INSERT @Missing VALUES (N'dbo.ErpNextApiConfigurations.ConfigurationRevision');

IF EXISTS (SELECT 1 FROM @Missing)
BEGIN
    SELECT Item AS MissingSchemaItem FROM @Missing ORDER BY Item;
    THROW 51060, 'Phase 1 schema validation failed. Review the missing items result set.', 1;
END;

DECLARE @IntegrationOwnership TABLE
(
    TableName sysname NOT NULL,
    TotalRows bigint NOT NULL,
    ResolvedRows bigint NOT NULL,
    UnresolvedRows bigint NOT NULL,
    QuarantinedRows bigint NOT NULL,
    InvalidRows bigint NOT NULL
);

DECLARE @TableName sysname;
DECLARE @Sql nvarchar(max);
DECLARE validation_cursor CURSOR LOCAL FAST_FORWARD FOR
SELECT name FROM sys.tables
WHERE schema_id = SCHEMA_ID(N'dbo')
  AND name IN (N'IntegrationRecordMap', N'SyncOutbox', N'SyncInbox', N'SyncAuditLog', N'IntegrationError')
ORDER BY name;

OPEN validation_cursor;
FETCH NEXT FROM validation_cursor INTO @TableName;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF COL_LENGTH(N'dbo.' + @TableName, N'CompanyId') IS NULL
       OR COL_LENGTH(N'dbo.' + @TableName, N'OwnershipState') IS NULL
        INSERT @IntegrationOwnership VALUES (@TableName, 0, 0, 0, 0, 1);
    ELSE
    BEGIN
        SET @Sql = N'SELECT N''' + REPLACE(@TableName, N'''', N'''''') + N''', COUNT_BIG(*),'
            + N' COALESCE(SUM(CASE WHEN CompanyId IS NOT NULL AND OwnershipState=N''Resolved'' THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END),0),'
            + N' COALESCE(SUM(CASE WHEN CompanyId IS NULL AND OwnershipState=N''Unresolved'' THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END),0),'
            + N' COALESCE(SUM(CASE WHEN CompanyId IS NULL AND OwnershipState=N''Quarantined'' THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END),0),'
            + N' COALESCE(SUM(CASE WHEN (CompanyId IS NULL AND OwnershipState=N''Resolved'')'
            + N' OR (CompanyId IS NOT NULL AND OwnershipState<>N''Resolved'') THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END),0)'
            + N' FROM dbo.' + QUOTENAME(@TableName) + N';';
        INSERT @IntegrationOwnership EXEC sys.sp_executesql @Sql;
    END;
    FETCH NEXT FROM validation_cursor INTO @TableName;
END;
CLOSE validation_cursor;
DEALLOCATE validation_cursor;

SELECT * FROM @IntegrationOwnership ORDER BY TableName;

SELECT
    (SELECT COUNT_BIG(*) FROM dbo.Companies) AS CompaniesBeforeAndAfterMustMatch,
    (SELECT COUNT_BIG(*) FROM dbo.Users) AS UsersBeforeAndAfterMustMatch,
    (SELECT COUNT_BIG(*) FROM dbo.CompanyTrials) AS CompaniesWithTrialRows,
    (SELECT COUNT_BIG(*) FROM dbo.ErpNextApiConfigurations WHERE CompanyId IS NULL) AS UnassignedLegacyErpConfigurations,
    (SELECT COUNT_BIG(*) FROM dbo.CompanyErpMappings WHERE IsVerified = 1) AS VerifiedCompanyErpMappings,
    (SELECT COUNT_BIG(*) FROM dbo.PlatformAdmins) AS ProvisionedPlatformAdmins;

SELECT CompanyId, StartedAtUtc, ExpiresAtUtc, ActivatedAtUtc, PaidPlanName, PaidExpiresAtUtc,
    TrialUserLimit, PaidUserLimit, Revision
FROM dbo.CompanyTrials
WHERE ExpiresAtUtc < StartedAtUtc
   OR TrialUserLimit NOT BETWEEN 1 AND 10000
   OR (PaidUserLimit IS NOT NULL AND PaidUserLimit NOT BETWEEN 1 AND 10000);

SELECT N'Phase 1 schema is present.' AS Result,
    N'Unresolved and unassigned rows are expected until reviewed operator backfill; application access must fail closed.' AS Reminder;

