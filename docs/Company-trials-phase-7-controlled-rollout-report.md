# Phase 7 — Controlled rollout safeguards

## Changes

- Added `Tools/Validate-HrmsRollout.ps1`, a read-only preflight that verifies disabled rollout flags, database configuration, persistent key ring and required migration assets.
- Added `Database/Scripts/009_RolloutReadinessValidation.sql`, a read-only evidence script for company/trial/admin/request counts, missing trial rows, unmapped companies and open upgrade requests.
- Updated the deployment checklist to require the new evidence and preflight steps.

## Verification

- Rollout preflight: all 6 checks passed.
- Company isolation/release checks: 9 passed.
- Main build: 0 errors.
- No production database, email, ERPNext, payment or file data was changed.

## Staging sequence

1. Back up database, application package, private files and Data Protection keys.
2. Apply migrations 002–008 on a restored copy; run them twice.
3. Execute script 009 and review every result with the DBA/operator.
4. Run `Tools/Validate-HrmsRollout.ps1`.
5. Provision Super Admin and configure protected SMTP.
6. Test two controlled companies and all T01–T18 acceptance scenarios.
7. Enable trial enforcement first; enable public signup only after acceptance evidence is approved.

Phase 7 is code/documentation complete. Actual production enablement remains an operator-controlled testing step.
