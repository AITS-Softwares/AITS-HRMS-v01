/* Read-only rollout evidence. Execute against a restored target database. */
SET NOCOUNT ON;
SELECT N'Companies' AS CheckName, COUNT_BIG(*) AS RowCount FROM dbo.Companies
UNION ALL SELECT N'CompanyTrials', COUNT_BIG(*) FROM dbo.CompanyTrials
UNION ALL SELECT N'PlatformAdmins', COUNT_BIG(*) FROM dbo.PlatformAdmins
UNION ALL SELECT N'UpgradeRequests', COUNT_BIG(*) FROM dbo.UpgradeRequests;
SELECT c.Id, c.CompanyName, c.IsActive,
       CASE WHEN t.CompanyId IS NULL THEN N'Missing trial row' ELSE N'Present' END AS TrialState
FROM dbo.Companies c LEFT JOIN dbo.CompanyTrials t ON t.CompanyId=c.Id ORDER BY c.Id;
SELECT N'Unmapped companies' AS CheckName, COUNT_BIG(*) AS RowCount FROM dbo.Companies c
WHERE NOT EXISTS (SELECT 1 FROM dbo.CompanyErpMappings m WHERE m.CompanyId=c.Id AND m.IsActive=1);
SELECT N'Open upgrade requests' AS CheckName, COUNT_BIG(*) AS RowCount FROM dbo.UpgradeRequests
WHERE Status IN (N'New',N'Under review',N'Awaiting payment');
