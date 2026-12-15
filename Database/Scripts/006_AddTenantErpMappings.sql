/* Company-owned ERPNext configuration and explicit app-company to ERP-company mapping. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRMS.TenantErpMappings.Schema.v1',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51040, 'Could not acquire the HRMS tenant ERP mapping schema lock.', 1;

    IF OBJECT_ID(N'dbo.Companies', N'U') IS NULL
        THROW 51041, 'HRMS dbo.Companies is missing.', 1;

    IF OBJECT_ID(N'dbo.ErpNextApiConfigurations', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.ErpNextApiConfigurations
        (
            Id int IDENTITY(1,1) NOT NULL,
            CompanyId int NULL,
            ConnectionName nvarchar(150) NOT NULL,
            SiteUrl nvarchar(2048) NOT NULL,
            ApiKeyProtected nvarchar(max) NOT NULL,
            ApiSecretProtected nvarchar(max) NOT NULL,
            IsVerified bit NOT NULL CONSTRAINT DF_ErpNextApiConfigurations_IsVerified DEFAULT (0),
            IsEnabled bit NOT NULL CONSTRAINT DF_ErpNextApiConfigurations_IsEnabled DEFAULT (1),
            ConfigurationRevision bigint NOT NULL CONSTRAINT DF_ErpNextApiConfigurations_Revision DEFAULT (0),
            LastTestedAt datetime2(7) NULL,
            LastTestedUser nvarchar(256) NULL,
            LastUpdatedAt datetime2(7) NOT NULL CONSTRAINT DF_ErpNextApiConfigurations_LastUpdated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_ErpNextApiConfigurations PRIMARY KEY (Id),
            CONSTRAINT FK_ErpNextApiConfigurations_Companies FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(Id)
        );
    END;

    IF COL_LENGTH(N'dbo.ErpNextApiConfigurations', N'CompanyId') IS NULL
        ALTER TABLE dbo.ErpNextApiConfigurations ADD CompanyId int NULL;
    IF COL_LENGTH(N'dbo.ErpNextApiConfigurations', N'IsEnabled') IS NULL
        ALTER TABLE dbo.ErpNextApiConfigurations ADD IsEnabled bit NOT NULL
            CONSTRAINT DF_ErpNextApiConfigurations_IsEnabled DEFAULT (1);
    IF COL_LENGTH(N'dbo.ErpNextApiConfigurations', N'ConfigurationRevision') IS NULL
        ALTER TABLE dbo.ErpNextApiConfigurations ADD ConfigurationRevision bigint NOT NULL
            CONSTRAINT DF_ErpNextApiConfigurations_Revision DEFAULT (0);

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.foreign_keys
        WHERE parent_object_id = OBJECT_ID(N'dbo.ErpNextApiConfigurations')
          AND name = N'FK_ErpNextApiConfigurations_Companies'
    )
        EXEC sys.sp_executesql N'
            ALTER TABLE dbo.ErpNextApiConfigurations WITH CHECK
                ADD CONSTRAINT FK_ErpNextApiConfigurations_Companies
                FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(Id);';

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.ErpNextApiConfigurations')
          AND name = N'UX_ErpNextApiConfigurations_Company'
    )
        EXEC sys.sp_executesql N'
            CREATE UNIQUE INDEX UX_ErpNextApiConfigurations_Company
                ON dbo.ErpNextApiConfigurations (CompanyId)
                WHERE CompanyId IS NOT NULL;';

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.ErpNextApiConfigurations')
          AND name = N'UX_ErpNextApiConfigurations_Company_Id'
    )
        EXEC sys.sp_executesql N'
            CREATE UNIQUE INDEX UX_ErpNextApiConfigurations_Company_Id
                ON dbo.ErpNextApiConfigurations (CompanyId, Id);';

    IF OBJECT_ID(N'dbo.CompanyErpMappings', N'U') IS NULL
    BEGIN
        EXEC sys.sp_executesql N'
            CREATE TABLE dbo.CompanyErpMappings
            (
                CompanyId int NOT NULL,
                ConfigurationId int NOT NULL,
                SiteUrlNormalized nvarchar(2048) NOT NULL,
                SiteUrlHash AS CONVERT(binary(32), HASHBYTES(''SHA2_256'', SiteUrlNormalized)) PERSISTED,
                ErpNextCompany nvarchar(255) NOT NULL,
                IsVerified bit NOT NULL CONSTRAINT DF_CompanyErpMappings_IsVerified DEFAULT (0),
                VerifiedBy nvarchar(320) NULL,
                VerifiedAtUtc datetime2(7) NULL,
                Revision bigint NOT NULL CONSTRAINT DF_CompanyErpMappings_Revision DEFAULT (0),
                CreatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_CompanyErpMappings_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
                UpdatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_CompanyErpMappings_UpdatedAtUtc DEFAULT SYSUTCDATETIME(),
                CONSTRAINT PK_CompanyErpMappings PRIMARY KEY (CompanyId),
                CONSTRAINT FK_CompanyErpMappings_Companies FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(Id),
                CONSTRAINT FK_CompanyErpMappings_ConfigurationOwner
                    FOREIGN KEY (CompanyId, ConfigurationId)
                    REFERENCES dbo.ErpNextApiConfigurations (CompanyId, Id),
                CONSTRAINT CK_CompanyErpMappings_Verification CHECK
                    ((IsVerified = 0 AND VerifiedAtUtc IS NULL)
                     OR (IsVerified = 1 AND VerifiedAtUtc IS NOT NULL AND VerifiedBy IS NOT NULL)),
                CONSTRAINT CK_CompanyErpMappings_SiteUrl CHECK
                    (SiteUrlNormalized = LOWER(RTRIM(SiteUrlNormalized))
                     AND RIGHT(SiteUrlNormalized, 1) <> N''/''),
                CONSTRAINT CK_CompanyErpMappings_ErpCompany CHECK
                    (LEN(LTRIM(RTRIM(ErpNextCompany))) > 0)
            );
            CREATE UNIQUE INDEX UX_CompanyErpMappings_Configuration
                ON dbo.CompanyErpMappings (ConfigurationId);
            CREATE UNIQUE INDEX UX_CompanyErpMappings_SiteHash_Company
                ON dbo.CompanyErpMappings (SiteUrlHash, ErpNextCompany);';
    END;

    IF COL_LENGTH(N'dbo.CompanyErpMappings', N'SiteUrlHash') IS NULL
        EXEC sys.sp_executesql N'
            ALTER TABLE dbo.CompanyErpMappings
                ADD SiteUrlHash AS CONVERT(binary(32), HASHBYTES(''SHA2_256'', SiteUrlNormalized)) PERSISTED;';

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.CompanyErpMappings')
          AND name = N'UX_CompanyErpMappings_SiteHash_Company'
    )
        EXEC sys.sp_executesql N'
            CREATE UNIQUE INDEX UX_CompanyErpMappings_SiteHash_Company
                ON dbo.CompanyErpMappings (SiteUrlHash, ErpNextCompany);';

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

