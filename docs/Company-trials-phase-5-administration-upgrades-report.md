# Phase 5 — Super administration, upgrades and protected email

## Delivered

- Added a separate HRMS Super Admin portal at `/SuperAdmin/Login` with its own cookie, role and validated security stamp.
- Added company dashboard/search, company detail, trial expiry editing, paid-plan activation, user allowances, suspension/restoration, upgrade inbox, platform configuration, audit history and password change.
- Added revision checks and transactional audit entries for administrative changes.
- Added company upgrade submission/history. The database unique index permits only one open request per company.
- Upgrade requests are saved before notification delivery; delivery failure marks the retained request and can be retried from the inbox.
- SMTP sender credentials are protected with the HRMS-only Data Protection purpose. Signup OTP and upgrade notifications now use the same protected database configuration.
- Removed plaintext SMTP username/password values from `appsettings.json`.
- Added an interactive first-admin provisioner; it never accepts or prints the password in command arguments.
- Ported the CRM page structure/workflow while applying the existing HRMS navy/teal styling and HRMS branding.
- GST administration was not ported because Phase 0 deferred CRM GST parity for HRMS.

## Security behavior

- Company sessions cannot authenticate to the Super Admin scheme.
- Five failed password attempts lock the platform administrator for 15 minutes.
- Password changes rotate the security stamp and revoke existing Super Admin sessions.
- SMTP passwords are never read back into a Razor model or rendered into HTML.
- Company/trial/paid/suspension/request updates require antiforgery validation, reasons where applicable, concurrency revisions and audit records.

## Validation completed

- Main application build: succeeded with 0 errors.
- Existing regression suites: 168 checks passed.
- Phase 5 suite: 17 checks passed.
- Trial and public-signup feature flags remain disabled.
- No production database, SMTP server or live HRMS company data was changed during validation.

## Operator test sequence

1. Back up the database, then apply migrations through `Database/Scripts/005_AddPlatformAdministration.sql` in numeric order.
2. Provision the first administrator from the project folder:
   `dotnet run -- --provision-super-admin admin@example.com`
3. Open `/SuperAdmin/Login`, sign in, then save Configuration with notification recipients and SMTP app password.
4. Verify dashboard search, trial expiry edit, paid activation/user limit, suspend/restore and Activity History.
5. Sign in as a company administrator, open **Plan & access**, submit an upgrade, and confirm duplicate open requests are rejected.
6. Confirm the request appears in Super Admin → Upgrade requests; test status updates, notification retry and paid activation.
7. Confirm a normal company account is redirected away from `/SuperAdmin/*`, and an expired company can access only plan/upgrade/logout routes.

Do not enable `CompanyTrials:Enabled` or `CompanyTrials:PublicSignupEnabled` until the migration, Super Admin account, protected SMTP settings and the checks above pass in the target environment.
