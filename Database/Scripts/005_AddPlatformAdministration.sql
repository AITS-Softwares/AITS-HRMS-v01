/* Separate platform administrators, audited state changes, upgrades, protected email and GST settings. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRMS.PlatformAdministration.Schema.v1',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51030, 'Could not acquire the HRMS platform-administration schema lock.', 1;

    IF OBJECT_ID(N'dbo.PlatformSettings', N'U') IS NULL
        THROW 51031, 'Apply 003_AddCompanyTrialCore.sql first.', 1;

    IF OBJECT_ID(N'dbo.PlatformAdmins', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.PlatformAdmins
        (
            Id int IDENTITY(1,1) NOT NULL,
            Email nvarchar(320) NOT NULL,
            PasswordHash nvarchar(1000) NOT NULL,
            SecurityStamp uniqueidentifier NOT NULL,
            IsActive bit NOT NULL CONSTRAINT DF_PlatformAdmins_IsActive DEFAULT (1),
            FailedAttempts int NOT NULL CONSTRAINT DF_PlatformAdmins_FailedAttempts DEFAULT (0),
            LockedUntilUtc datetime2(7) NULL,
            CreatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_PlatformAdmins_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
            ModifiedAtUtc datetime2(7) NULL,
            CONSTRAINT PK_PlatformAdmins PRIMARY KEY (Id),
            CONSTRAINT CK_PlatformAdmins_FailedAttempts CHECK (FailedAttempts >= 0)
        );
        CREATE UNIQUE INDEX UX_PlatformAdmins_NormalizedEmail
            ON dbo.PlatformAdmins (Email);
    END;

    IF OBJECT_ID(N'dbo.PlatformAudit', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.PlatformAudit
        (
            Id bigint IDENTITY(1,1) NOT NULL,
            CompanyId int NULL,
            Actor nvarchar(320) NOT NULL,
            Action nvarchar(100) NOT NULL,
            BeforeValue nvarchar(max) NOT NULL,
            AfterValue nvarchar(max) NOT NULL,
            Reason nvarchar(500) NOT NULL,
            CorrelationId uniqueidentifier NOT NULL CONSTRAINT DF_PlatformAudit_CorrelationId DEFAULT NEWID(),
            ChangedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_PlatformAudit_ChangedAtUtc DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_PlatformAudit PRIMARY KEY (Id),
            CONSTRAINT FK_PlatformAudit_Companies FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(Id),
            CONSTRAINT CK_PlatformAudit_Reason CHECK (LEN(LTRIM(RTRIM(Reason))) > 0),
            CONSTRAINT CK_PlatformAudit_BeforeJson CHECK (ISJSON(BeforeValue) = 1),
            CONSTRAINT CK_PlatformAudit_AfterJson CHECK (ISJSON(AfterValue) = 1)
        );
        CREATE INDEX IX_PlatformAudit_Company_Id ON dbo.PlatformAudit (CompanyId, Id DESC);
        CREATE INDEX IX_PlatformAudit_ChangedAtUtc ON dbo.PlatformAudit (ChangedAtUtc DESC);
    END;

    IF OBJECT_ID(N'dbo.UpgradeRequests', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.UpgradeRequests
        (
            Id int IDENTITY(1,1) NOT NULL,
            CompanyId int NOT NULL,
            RequestedBy nvarchar(320) NOT NULL,
            PlanName nvarchar(100) NOT NULL,
            RequestedUserLimit int NOT NULL,
            Message nvarchar(2000) NOT NULL,
            Status nvarchar(30) NOT NULL CONSTRAINT DF_UpgradeRequests_Status DEFAULT (N'New'),
            SubmittedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_UpgradeRequests_SubmittedAtUtc DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_UpgradeRequests_UpdatedAtUtc DEFAULT SYSUTCDATETIME(),
            Revision int NOT NULL CONSTRAINT DF_UpgradeRequests_Revision DEFAULT (0),
            EmailState nvarchar(30) NOT NULL CONSTRAINT DF_UpgradeRequests_EmailState DEFAULT (N'Not configured'),
            EmailError nvarchar(1000) NULL,
            CONSTRAINT PK_UpgradeRequests PRIMARY KEY (Id),
            CONSTRAINT FK_UpgradeRequests_Companies FOREIGN KEY (CompanyId) REFERENCES dbo.Companies(Id),
            CONSTRAINT CK_UpgradeRequests_UserLimit CHECK (RequestedUserLimit BETWEEN 1 AND 10000),
            CONSTRAINT CK_UpgradeRequests_Status CHECK
                (Status IN (N'New', N'Under review', N'Awaiting payment', N'Activated', N'Rejected', N'Cancelled')),
            CONSTRAINT CK_UpgradeRequests_EmailState CHECK
                (EmailState IN (N'Not configured', N'Pending', N'Successful', N'Failed'))
        );
        CREATE UNIQUE INDEX UX_UpgradeRequests_OpenCompany
            ON dbo.UpgradeRequests (CompanyId)
            WHERE Status IN (N'New', N'Under review', N'Awaiting payment');
        CREATE INDEX IX_UpgradeRequests_Status_Submitted
            ON dbo.UpgradeRequests (Status, SubmittedAtUtc DESC);
    END;

    IF COL_LENGTH(N'dbo.PlatformSettings', N'SenderEmail') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD SenderEmail nvarchar(320) NOT NULL
            CONSTRAINT DF_PlatformSettings_SenderEmail DEFAULT (N'');
    IF COL_LENGTH(N'dbo.PlatformSettings', N'SmtpPasswordProtected') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD SmtpPasswordProtected nvarchar(max) NOT NULL
            CONSTRAINT DF_PlatformSettings_SmtpPasswordProtected DEFAULT (N'');
    IF COL_LENGTH(N'dbo.PlatformSettings', N'SmtpHost') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD SmtpHost nvarchar(255) NOT NULL
            CONSTRAINT DF_PlatformSettings_SmtpHost DEFAULT (N'');
    IF COL_LENGTH(N'dbo.PlatformSettings', N'SmtpPort') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD SmtpPort int NOT NULL
            CONSTRAINT DF_PlatformSettings_SmtpPort DEFAULT (587);
    IF COL_LENGTH(N'dbo.PlatformSettings', N'SmtpEnableSsl') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD SmtpEnableSsl bit NOT NULL
            CONSTRAINT DF_PlatformSettings_SmtpEnableSsl DEFAULT (1);
    IF COL_LENGTH(N'dbo.PlatformSettings', N'EmailConfigured') IS NULL
        ALTER TABLE dbo.PlatformSettings ADD EmailConfigured bit NOT NULL
            CONSTRAINT DF_PlatformSettings_EmailConfigured DEFAULT (0);

    IF OBJECT_ID(N'dbo.PlatformErpNextGstSettings', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.PlatformErpNextGstSettings
        (
            Id int NOT NULL,
            Url nvarchar(500) NOT NULL CONSTRAINT DF_PlatformGst_Url DEFAULT (N''),
            GstMethod nvarchar(255) NOT NULL,
            ApiKeyProtected nvarchar(max) NOT NULL CONSTRAINT DF_PlatformGst_ApiKey DEFAULT (N''),
            ApiSecretProtected nvarchar(max) NOT NULL CONSTRAINT DF_PlatformGst_ApiSecret DEFAULT (N''),
            Revision int NOT NULL CONSTRAINT DF_PlatformGst_Revision DEFAULT (0),
            UpdatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_PlatformGst_UpdatedAtUtc DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_PlatformErpNextGstSettings PRIMARY KEY (Id),
            CONSTRAINT CK_PlatformErpNextGstSettings_Singleton CHECK (Id = 1)
        );
        INSERT dbo.PlatformErpNextGstSettings (Id, GstMethod)
        VALUES (1, N'/api/method/india_compliance.gst_india.utils.gstin_info.get_gstin_info');
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

