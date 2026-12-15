/*
    Adds nullable ownership plus an explicit state to existing integration data.
    Existing rows become Unresolved. No company is guessed or assigned.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRMS.IntegrationTenantOwnership.Schema.v1',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51050, 'Could not acquire the HRMS integration ownership schema lock.', 1;

    IF OBJECT_ID(N'dbo.Companies', N'U') IS NULL
        THROW 51051, 'HRMS dbo.Companies is missing.', 1;

    DECLARE @Tables TABLE (TableName sysname NOT NULL PRIMARY KEY);
    INSERT @Tables (TableName) VALUES
        (N'IntegrationRecordMap'),
        (N'SyncOutbox'),
        (N'SyncInbox'),
        (N'SyncAuditLog'),
        (N'IntegrationError');

    DECLARE @TableName sysname;
    DECLARE @Sql nvarchar(max);
    DECLARE ownership_cursor CURSOR LOCAL FAST_FORWARD FOR
        SELECT TableName FROM @Tables ORDER BY TableName;

    OPEN ownership_cursor;
    FETCH NEXT FROM ownership_cursor INTO @TableName;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        IF OBJECT_ID(N'dbo.' + @TableName, N'U') IS NOT NULL
        BEGIN
            IF COL_LENGTH(N'dbo.' + @TableName, N'CompanyId') IS NULL
            BEGIN
                SET @Sql = N'ALTER TABLE dbo.' + QUOTENAME(@TableName)
                    + N' ADD CompanyId int NULL;';
                EXEC sys.sp_executesql @Sql;
            END;

            IF COL_LENGTH(N'dbo.' + @TableName, N'OwnershipState') IS NULL
            BEGIN
                SET @Sql = N'ALTER TABLE dbo.' + QUOTENAME(@TableName)
                    + N' ADD OwnershipState nvarchar(20) NOT NULL CONSTRAINT '
                    + QUOTENAME(N'DF_' + @TableName + N'_OwnershipState')
                    + N' DEFAULT (N''Unresolved'');';
                EXEC sys.sp_executesql @Sql;
            END;

            IF NOT EXISTS
            (
                SELECT 1 FROM sys.foreign_keys
                WHERE parent_object_id = OBJECT_ID(N'dbo.' + @TableName)
                  AND name = N'FK_' + @TableName + N'_Companies'
            )
            BEGIN
                SET @Sql = N'ALTER TABLE dbo.' + QUOTENAME(@TableName)
                    + N' WITH CHECK ADD CONSTRAINT '
                    + QUOTENAME(N'FK_' + @TableName + N'_Companies')
                    + N' FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(Id);';
                EXEC sys.sp_executesql @Sql;
            END;

            IF NOT EXISTS
            (
                SELECT 1 FROM sys.check_constraints
                WHERE parent_object_id = OBJECT_ID(N'dbo.' + @TableName)
                  AND name = N'CK_' + @TableName + N'_OwnershipState'
            )
            BEGIN
                SET @Sql = N'ALTER TABLE dbo.' + QUOTENAME(@TableName)
                    + N' WITH CHECK ADD CONSTRAINT '
                    + QUOTENAME(N'CK_' + @TableName + N'_OwnershipState')
                    + N' CHECK ((CompanyId IS NOT NULL AND OwnershipState = N''Resolved'')'
                    + N' OR (CompanyId IS NULL AND OwnershipState IN (N''Unresolved'', N''Quarantined'')));';
                EXEC sys.sp_executesql @Sql;
            END;

            IF NOT EXISTS
            (
                SELECT 1 FROM sys.indexes
                WHERE object_id = OBJECT_ID(N'dbo.' + @TableName)
                  AND name = N'IX_' + @TableName + N'_Company'
            )
            BEGIN
                SET @Sql = N'CREATE INDEX ' + QUOTENAME(N'IX_' + @TableName + N'_Company')
                    + N' ON dbo.' + QUOTENAME(@TableName)
                    + N' (CompanyId, OwnershipState);';
                EXEC sys.sp_executesql @Sql;
            END;
        END;

        FETCH NEXT FROM ownership_cursor INTO @TableName;
    END;
    CLOSE ownership_cursor;
    DEALLOCATE ownership_cursor;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF CURSOR_STATUS('local', 'ownership_cursor') >= 0 CLOSE ownership_cursor;
    IF CURSOR_STATUS('local', 'ownership_cursor') > -3 DEALLOCATE ownership_cursor;
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

