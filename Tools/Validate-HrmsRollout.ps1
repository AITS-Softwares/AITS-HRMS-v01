[CmdletBinding()]
param([string]$ProjectRoot)
$ErrorActionPreference = 'Stop'
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($ProjectRoot)) { $ProjectRoot = (Resolve-Path (Join-Path $scriptRoot '..')).Path }
$config = Get-Content -LiteralPath (Join-Path $ProjectRoot 'appsettings.json') -Raw | ConvertFrom-Json
$checks = [ordered]@{
    'Trial enforcement disabled' = -not [bool]$config.CompanyTrials.Enabled
    'Public signup disabled' = -not [bool]$config.CompanyTrials.PublicSignupEnabled
    'Default connection exists' = -not [string]::IsNullOrWhiteSpace([string]$config.ConnectionStrings.DefaultConnection)
    'Persistent key-ring directory exists' = Test-Path (Join-Path $ProjectRoot 'App_Data\DataProtectionKeys')
    'Platform migration exists' = Test-Path (Join-Path $ProjectRoot 'Database\Scripts\005_AddPlatformAdministration.sql')
    'Isolation validation exists' = Test-Path (Join-Path $ProjectRoot 'Database\Scripts\008_CompanyIsolation_PostMigrationValidation.sql')
}
$checks.GetEnumerator() | ForEach-Object { '{0}: {1}' -f $_.Key, ($(if ($_.Value) { 'PASS' } else { 'FAIL' })) }
$failed = @($checks.GetEnumerator() | Where-Object { -not $_.Value })
if ($failed.Count -gt 0) { throw "Rollout preflight failed: $($failed.Name -join ', ')" }
Write-Output 'Rollout preflight passed. Production flags remain disabled.'
