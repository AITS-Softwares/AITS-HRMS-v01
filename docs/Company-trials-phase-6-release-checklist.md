# Phase 6 — Validation and deployment handoff

## Environment setup

1. Use a restored copy of the HRMS database and a test ERPNext site. Keep trial flags disabled.
2. Back up the database, app package, private uploads and `App_Data/DataProtectionKeys`.
3. Confirm `ConnectionStrings:DefaultConnection`, the persistent Data Protection key directory, and trusted company ERP mappings.
4. Apply scripts `002` through `008` in order with a DBA account. Run each script twice on the restored copy; the second run must remain safe and idempotent. Execute read-only evidence script `009_RolloutReadinessValidation.sql`.
5. Provision a separate Super Admin and configure protected SMTP in Super Admin → Configuration.

## Acceptance evidence

- Build completes with zero errors.
- Existing regression suites and `CompanyAccessChecks`, `CompanySignupOtpChecks`, `PlatformAdminChecks`, and `CompanyIsolationChecks` pass.
- Seed Company A/B, an expired company, suspended company, legacy company and unmapped company in a temporary database.
- Verify lists, searches, direct IDs, writes, files, ERPNext reports/actions, cache scopes, jobs, OTP, caps, upgrades and Super Admin boundaries for both companies.
- Record migration row counts, unresolved ownership, cross-links and blocked modules. No unexplained cross-company row may remain.
- Run `Tools/Validate-HrmsRollout.ps1` before each staged deployment.

## Rollout and recovery

1. Deploy with `CompanyTrials:Enabled=false` and `PublicSignupEnabled=false`.
2. Verify two controlled companies end-to-end, then enable trial enforcement only.
3. Monitor tenant-tagged authorization failures, upgrade delivery and background jobs without logging sensitive payloads.
4. Enable public signup only after the complete isolation gate passes.
5. If isolation fails, disable signup and affected tenant operations immediately; preserve new records/audit history and use a reviewed recovery build or rehearsed restore.

## Current status

- No live customer-data, payment or real-email tests were performed.
- Production rollout remains operator/DBA-controlled.
- GST parity remains deferred as recorded in Phase 0.
