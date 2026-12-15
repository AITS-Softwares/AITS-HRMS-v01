/*
    Read-only preflight. Run before 003_AddCompanyTrialCore.sql.
    This script reports legacy ownership gaps and never assigns a tenant.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.Companies', N'U') IS NULL
    THROW 51000, 'HRMS dbo.Companies is missing. Select the correct restored HRMS database.', 1;

IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
    THROW 51001, 'HRMS dbo.Users is missing. Select the correct restored HRMS database.', 1;

SELECT
    DB_NAME() AS DatabaseName,
    SYSUTCDATETIME() AS CheckedAtUtc,
    (SELECT COUNT_BIG(*) FROM dbo.Companies) AS CompanyCount,
    (SELECT COUNT_BIG(*) FROM dbo.Users) AS UserCount,
    (SELECT COUNT_BIG(*) FROM dbo.Users WHERE CompanyId IS NULL) AS UsersWithoutCompany,
    (SELECT COUNT_BIG(*) FROM dbo.Users u
        WHERE u.CompanyId IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM dbo.Companies c WHERE c.Id = u.CompanyId)) AS UsersWithInvalidCompany;

SELECT LOWER(LTRIM(RTRIM(OfficialEmail))) AS NormalizedEmail, COUNT_BIG(*) AS DuplicateCount
FROM dbo.Companies
GROUP BY LOWER(LTRIM(RTRIM(OfficialEmail)))
HAVING COUNT_BIG(*) > 1;

SELECT LOWER(LTRIM(RTRIM(Email))) AS NormalizedEmail, COUNT_BIG(*) AS DuplicateCount
FROM dbo.Users
WHERE IsDeleted = 0
GROUP BY LOWER(LTRIM(RTRIM(Email)))
HAVING COUNT_BIG(*) > 1;

SELECT u.Id, u.Email, u.Role, u.IsActive, u.IsDeleted, u.CompanyId,
    CASE
        WHEN u.CompanyId IS NULL THEN N'Unresolved'
        WHEN c.Id IS NULL THEN N'Invalid company reference'
        ELSE N'Resolved'
    END AS OwnershipState
FROM dbo.Users u
LEFT JOIN dbo.Companies c ON c.Id = u.CompanyId
WHERE u.CompanyId IS NULL OR c.Id IS NULL
ORDER BY u.Id;

IF OBJECT_ID(N'dbo.ErpNextApiConfigurations', N'U') IS NOT NULL
BEGIN
    SELECT Id, ConnectionName, SiteUrl, IsVerified, LastTestedAt, LastUpdatedAt,
        CAST(N'Legacy global configuration; an operator must assign it to one verified company.' AS nvarchar(200)) AS RequiredAction
    FROM dbo.ErpNextApiConfigurations
    ORDER BY Id;
END;

DECLARE @OwnershipReport TABLE
(
    TableName sysname NOT NULL,
    TotalRows bigint NOT NULL,
    RowsWithoutCompany bigint NULL,
    RequiredAction nvarchar(300) NOT NULL
);

DECLARE @TableName sysname;
DECLARE @Sql nvarchar(max);
DECLARE ownership_cursor CURSOR LOCAL FAST_FORWARD FOR
SELECT t.name
FROM sys.tables t
WHERE t.schema_id = SCHEMA_ID(N'dbo')
  AND EXISTS
      (SELECT 1 FROM sys.columns c WHERE c.object_id = t.object_id AND c.name = N'CompanyId')
ORDER BY t.name;

OPEN ownership_cursor;
FETCH NEXT FROM ownership_cursor INTO @TableName;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Sql = N'SELECT N''' + REPLACE(@TableName, N'''', N'''''') + N''', COUNT_BIG(*),'
        + N' SUM(CASE WHEN CompanyId IS NULL THEN CONVERT(bigint,1) ELSE CONVERT(bigint,0) END),'
        + N' N''Review evidence; backfill only verified ownership and quarantine unresolved rows.'''
        + N' FROM dbo.' + QUOTENAME(@TableName) + N';';
    INSERT @OwnershipReport EXEC sys.sp_executesql @Sql;
    FETCH NEXT FROM ownership_cursor INTO @TableName;
END;
CLOSE ownership_cursor;
DEALLOCATE ownership_cursor;

SELECT * FROM @OwnershipReport ORDER BY TableName;

SELECT t.name AS IntegrationTable, SUM(p.rows) AS ExistingRows,
    N'Existing rows will remain unresolved until an operator verifies ownership.' AS RequiredAction
FROM sys.tables t
JOIN sys.partitions p ON p.object_id = t.object_id AND p.index_id IN (0, 1)
WHERE t.schema_id = SCHEMA_ID(N'dbo')
  AND t.name IN (N'IntegrationRecordMap', N'SyncOutbox', N'SyncInbox', N'SyncAuditLog', N'IntegrationError')
GROUP BY t.name
ORDER BY t.name;

SELECT
    N'Preflight does not modify data.' AS Result,
    N'Review every unresolved row and the legacy ERPNext configuration before operator backfill.' AS NextStep;

