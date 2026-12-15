/*
    OPERATOR TEMPLATE — not an automatic migration.

    1. Run 002_CompanyIsolation_Preflight.sql and archive its results.
    2. Establish ownership using reviewed business evidence.
    3. Copy one block at a time, replace every placeholder, and execute under DBA review.
    4. Never assign all unresolved rows to the first company.

    This file deliberately performs no UPDATE/INSERT when run unchanged.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

SELECT N'NO DATA CHANGED' AS Result,
       N'Use reviewed, explicit statements based on the examples below.' AS RequiredAction;

/* Example: assign the one verified legacy ERPNext configuration.

DECLARE @CompanyId int = <verified app company id>;
DECLARE @ConfigurationId int = <verified ERP configuration id>;
DECLARE @SiteUrlNormalized nvarchar(2048) = N'<lowercase URL without trailing slash>';
DECLARE @ErpNextCompany nvarchar(255) = N'<exact ERPNext Company identifier>';
DECLARE @PlatformActor nvarchar(320) = N'<provisioned platform admin email>';

BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.Companies WHERE Id = @CompanyId)
    THROW 51100, 'Verified company does not exist.', 1;

UPDATE dbo.ErpNextApiConfigurations
SET CompanyId = @CompanyId,
    ConfigurationRevision = ConfigurationRevision + 1,
    IsVerified = 0,
    LastUpdatedAt = SYSUTCDATETIME()
WHERE Id = @ConfigurationId AND CompanyId IS NULL;

IF @@ROWCOUNT <> 1
    THROW 51101, 'Configuration was not uniquely unassigned.', 1;

INSERT dbo.CompanyErpMappings
    (CompanyId, ConfigurationId, SiteUrlNormalized, ErpNextCompany, IsVerified, VerifiedBy, VerifiedAtUtc)
VALUES
    (@CompanyId, @ConfigurationId, @SiteUrlNormalized, @ErpNextCompany, 0, NULL, NULL);

-- Verification is a separate trusted operation after connection and ownership tests.
COMMIT TRANSACTION;
*/

/* Example: resolve one reviewed integration row.

DECLARE @CompanyId int = <verified app company id>;
DECLARE @RecordMapId int = <reviewed IntegrationRecordMap id>;

UPDATE dbo.IntegrationRecordMap
SET CompanyId = @CompanyId, OwnershipState = N'Resolved'
WHERE Id = @RecordMapId AND CompanyId IS NULL AND OwnershipState = N'Unresolved';

IF @@ROWCOUNT <> 1
    THROW 51102, 'The integration row was not uniquely unresolved.', 1;
*/

/* Example: quarantine ambiguous rows so application code cannot use them.

UPDATE dbo.IntegrationRecordMap
SET OwnershipState = N'Quarantined'
WHERE Id IN (<explicit reviewed ids>)
  AND CompanyId IS NULL
  AND OwnershipState = N'Unresolved';
*/

