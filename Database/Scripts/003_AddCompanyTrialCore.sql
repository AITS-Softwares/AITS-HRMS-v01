/* Core trial/subscription state. Existing companies intentionally receive no trial row. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRMS.CompanyTrialCore.Schema.v1',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51010, 'Could not acquire the HRMS company-trial schema lock.', 1;

    IF OBJECT_ID(N'dbo.Companies', N'U') IS NULL
        THROW 51011, 'HRMS dbo.Companies is missing.', 1;

    IF COL_LENGTH(N'dbo.Companies', N'PlatformRevision') IS NULL
        ALTER TABLE dbo.Companies ADD PlatformRevision int NOT NULL
            CONSTRAINT DF_Companies_PlatformRevision DEFAULT (0);

    IF COL_LENGTH(N'dbo.Companies', N'AuthorizationRevision') IS NULL
        ALTER TABLE dbo.Companies ADD AuthorizationRevision bigint NOT NULL
            CONSTRAINT DF_Companies_AuthorizationRevision DEFAULT (0);

    IF OBJECT_ID(N'dbo.CompanyTrials', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.CompanyTrials
        (
            CompanyId int NOT NULL,
            StartedAtUtc datetime2(7) NOT NULL,
            ExpiresAtUtc datetime2(7) NOT NULL,
            ActivatedAtUtc datetime2(7) NULL,
            PaidPlanName nvarchar(100) NULL,
            PaidExpiresAtUtc datetime2(7) NULL,
            TrialUserLimit int NOT NULL CONSTRAINT DF_CompanyTrials_TrialUserLimit DEFAULT (3),
            PaidUserLimit int NULL,
            Revision int NOT NULL CONSTRAINT DF_CompanyTrials_Revision DEFAULT (0),
            ModifiedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_CompanyTrials_ModifiedAtUtc DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_CompanyTrials PRIMARY KEY (CompanyId),
            CONSTRAINT FK_CompanyTrials_Companies FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(Id),
            CONSTRAINT CK_CompanyTrials_TrialDates CHECK (ExpiresAtUtc >= StartedAtUtc),
            CONSTRAINT CK_CompanyTrials_TrialUserLimit CHECK (TrialUserLimit BETWEEN 1 AND 10000),
            CONSTRAINT CK_CompanyTrials_PaidUserLimit CHECK (PaidUserLimit IS NULL OR PaidUserLimit BETWEEN 1 AND 10000)
        );
    END;

    IF COL_LENGTH(N'dbo.CompanyTrials', N'PaidPlanName') IS NULL
        ALTER TABLE dbo.CompanyTrials ADD PaidPlanName nvarchar(100) NULL;
    IF COL_LENGTH(N'dbo.CompanyTrials', N'PaidExpiresAtUtc') IS NULL
        ALTER TABLE dbo.CompanyTrials ADD PaidExpiresAtUtc datetime2(7) NULL;
    IF COL_LENGTH(N'dbo.CompanyTrials', N'TrialUserLimit') IS NULL
        ALTER TABLE dbo.CompanyTrials ADD TrialUserLimit int NOT NULL
            CONSTRAINT DF_CompanyTrials_TrialUserLimit DEFAULT (3);
    IF COL_LENGTH(N'dbo.CompanyTrials', N'PaidUserLimit') IS NULL
        ALTER TABLE dbo.CompanyTrials ADD PaidUserLimit int NULL;
    IF COL_LENGTH(N'dbo.CompanyTrials', N'Revision') IS NULL
        ALTER TABLE dbo.CompanyTrials ADD Revision int NOT NULL
            CONSTRAINT DF_CompanyTrials_Revision DEFAULT (0);
    IF COL_LENGTH(N'dbo.CompanyTrials', N'ModifiedAtUtc') IS NULL
        ALTER TABLE dbo.CompanyTrials ADD ModifiedAtUtc datetime2(7) NOT NULL
            CONSTRAINT DF_CompanyTrials_ModifiedAtUtc DEFAULT SYSUTCDATETIME();

    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CompanyTrials_TrialDates')
        ALTER TABLE dbo.CompanyTrials WITH CHECK ADD CONSTRAINT CK_CompanyTrials_TrialDates
            CHECK (ExpiresAtUtc >= StartedAtUtc);
    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CompanyTrials_TrialUserLimit')
        ALTER TABLE dbo.CompanyTrials WITH CHECK ADD CONSTRAINT CK_CompanyTrials_TrialUserLimit
            CHECK (TrialUserLimit BETWEEN 1 AND 10000);
    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_CompanyTrials_PaidUserLimit')
        ALTER TABLE dbo.CompanyTrials WITH CHECK ADD CONSTRAINT CK_CompanyTrials_PaidUserLimit
            CHECK (PaidUserLimit IS NULL OR PaidUserLimit BETWEEN 1 AND 10000);

    IF OBJECT_ID(N'dbo.PlatformSettings', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.PlatformSettings
        (
            Id int NOT NULL,
            TrialDays int NOT NULL,
            TrialUserLimit int NOT NULL,
            PaidPlans nvarchar(2000) NOT NULL CONSTRAINT DF_PlatformSettings_PaidPlans DEFAULT (N'Standard'),
            PaidPlanDetailsJson nvarchar(max) NOT NULL CONSTRAINT DF_PlatformSettings_PaidPlanDetails DEFAULT (N'[]'),
            UpgradeEmails nvarchar(2000) NOT NULL CONSTRAINT DF_PlatformSettings_UpgradeEmails DEFAULT (N''),
            Revision int NOT NULL CONSTRAINT DF_PlatformSettings_Revision DEFAULT (0),
            UpdatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_PlatformSettings_UpdatedAtUtc DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_PlatformSettings PRIMARY KEY (Id),
            CONSTRAINT CK_PlatformSettings_Singleton CHECK (Id = 1),
            CONSTRAINT CK_PlatformSettings_TrialDays CHECK (TrialDays BETWEEN 1 AND 365),
            CONSTRAINT CK_PlatformSettings_TrialUserLimit CHECK (TrialUserLimit BETWEEN 1 AND 10000),
            CONSTRAINT CK_PlatformSettings_PaidPlanDetailsJson CHECK (ISJSON(PaidPlanDetailsJson) = 1)
        );
        INSERT dbo.PlatformSettings (Id, TrialDays, TrialUserLimit)
        VALUES (1, 14, 3);
    END;

    IF COL_LENGTH(N'dbo.PlatformSettings', N'PaidPlanDetailsJson') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD PaidPlanDetailsJson nvarchar(max) NOT NULL
            CONSTRAINT DF_PlatformSettings_PaidPlanDetails DEFAULT (N'[]');
    IF COL_LENGTH(N'dbo.PlatformSettings', N'UpdatedAtUtc') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD UpdatedAtUtc datetime2(7) NOT NULL
            CONSTRAINT DF_PlatformSettings_UpdatedAtUtc DEFAULT SYSUTCDATETIME();

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

