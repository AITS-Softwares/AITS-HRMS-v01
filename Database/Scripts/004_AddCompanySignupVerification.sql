/* OTP state only. Sending/verifying an OTP does not create a company or trial. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRMS.CompanySignupVerification.Schema.v1',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51020, 'Could not acquire the HRMS signup-verification schema lock.', 1;

    IF OBJECT_ID(N'dbo.CompanyTrials', N'U') IS NULL
        THROW 51021, 'Apply 003_AddCompanyTrialCore.sql first.', 1;

    IF OBJECT_ID(N'dbo.PendingCompanySignups', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.PendingCompanySignups
        (
            Id uniqueidentifier NOT NULL,
            Email nvarchar(320) NOT NULL,
            ProtectedPayload nvarchar(max) NOT NULL,
            ProtectedCodeHash nvarchar(max) NOT NULL,
            ExpiresAtUtc datetime2(7) NOT NULL,
            LastSentAtUtc datetime2(7) NOT NULL,
            Attempts int NOT NULL CONSTRAINT DF_PendingCompanySignups_Attempts DEFAULT (0),
            VerifiedAtUtc datetime2(7) NULL,
            ConsumedAtUtc datetime2(7) NULL,
            CreatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_PendingCompanySignups_CreatedAtUtc DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_PendingCompanySignups PRIMARY KEY (Id),
            CONSTRAINT UQ_PendingCompanySignups_Email UNIQUE (Email),
            CONSTRAINT CK_PendingCompanySignups_Attempts CHECK (Attempts BETWEEN 0 AND 5),
            CONSTRAINT CK_PendingCompanySignups_Expiry CHECK (ExpiresAtUtc >= LastSentAtUtc),
            CONSTRAINT CK_PendingCompanySignups_Consumption CHECK
                (ConsumedAtUtc IS NULL OR VerifiedAtUtc IS NOT NULL)
        );
    END;

    IF COL_LENGTH(N'dbo.PendingCompanySignups', N'VerifiedAtUtc') IS NULL
        ALTER TABLE dbo.PendingCompanySignups ADD VerifiedAtUtc datetime2(7) NULL;
    IF COL_LENGTH(N'dbo.PendingCompanySignups', N'ConsumedAtUtc') IS NULL
        ALTER TABLE dbo.PendingCompanySignups ADD ConsumedAtUtc datetime2(7) NULL;
    IF COL_LENGTH(N'dbo.PendingCompanySignups', N'CreatedAtUtc') IS NULL
        ALTER TABLE dbo.PendingCompanySignups ADD CreatedAtUtc datetime2(7) NOT NULL
            CONSTRAINT DF_PendingCompanySignups_CreatedAtUtc DEFAULT SYSUTCDATETIME();

    IF NOT EXISTS
    (
        SELECT 1 FROM sys.indexes
        WHERE object_id = OBJECT_ID(N'dbo.PendingCompanySignups')
          AND name = N'IX_PendingCompanySignups_Cleanup'
    )
        CREATE INDEX IX_PendingCompanySignups_Cleanup
            ON dbo.PendingCompanySignups (LastSentAtUtc, ConsumedAtUtc);

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

