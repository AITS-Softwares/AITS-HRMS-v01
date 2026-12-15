# Phase 6 — Validation and deployment handoff

## Completed

- Added `CompanyIsolationChecks` for tenant boundary, trial routing, ERP path/response guards, private files, upgrade uniqueness and rollout defaults.
- Added the environment setup, backup/key-ring, migration, acceptance and recovery checklist.
- Kept trial enforcement and public signup disabled by default.
- No live customer database, ERPNext, SMTP, payment or private-file test was used.

## Automated evidence

- Main build: 0 errors.
- Existing suites: 168 checks passed.
- Phase 5 platform-admin suite: 17 checks passed.
- Phase 6 isolation/release suite: 9 checks passed.

Existing suite breakdown: AppSearch 14, ATSReport 15, AttendanceReport 17, CompanyAccess 27, Signup/Access 11, EmployeeMaster 22, PayrollActions 46, Performance 16.

## Release gate

Production enablement still requires DBA/operator execution on a restored copy: apply migrations 002–008 twice, reconcile ownership, seed two controlled companies and verify T01–T18 from the handoff before enabling `CompanyTrials:Enabled`, then separately `CompanyTrials:PublicSignupEnabled`.

See [phase 6 release checklist](Company-trials-phase-6-release-checklist.md).
