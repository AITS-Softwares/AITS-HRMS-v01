# Phase 4 — Signup, access states and user caps

Completed: 7 December 2026

## Outcome

HRMS now has the CRM-style trial signup and access-state workflow adapted to the HRMS tenant boundary and navy/teal interface. Public signup remains disabled in `appsettings.json`; the implementation is ready for controlled testing but must not be enabled in production before the remaining administration and release phases are complete.

## Implemented

- Six-digit official-email OTP with:
  - 10-minute lifetime;
  - five failed attempts;
  - 60-second resend interval;
  - 30-minute verified-session binding;
  - constant-time protected hash comparison;
  - no plaintext OTP persistence or display;
  - delivery-failure rollback that preserves the previously delivered code.
- Sending and verifying an OTP creates no company and starts no trial.
- Final form submission uses one serializable transaction to:
  - revalidate the same verified email and browser session;
  - prevent duplicate official email registration;
  - create the company;
  - snapshot current `PlatformSettings` trial days and user allowance;
  - create the trial using database UTC;
  - consume the verification against replay.
- Trial and paid access enforcement in tenant middleware:
  - business HTML requests redirect to Plan & access when expired;
  - JSON/mutation requests receive 403;
  - login, logout and Plan & access remain available;
  - legacy companies without trial rows retain access;
  - legacy paid companies without paid expiry retain access;
  - the feature flag can defer expiry enforcement but cannot disable company isolation.
- HRMS-styled trial landing, registration and Plan & access pages.
- Three-day warning banner in the existing HRMS layout.
- Shared transactional `CompanyUserCapacityService` used by:
  - ordinary `Users/Create`;
  - employee-linked `EmployeeAppAccessStore.Create`.
- Capacity rules count all non-deleted app users, including inactive users, and exclude the company administrator login. Legacy paid null allowances remain unlimited.
- Concurrent creation is serialized per company with a transaction-owned SQL application lock.
- The login page shows public trial registration only when both signup flags are enabled.

## Feature flags

They intentionally remain false:

```json
"CompanyTrials": {
  "Enabled": false,
  "PublicSignupEnabled": false,
  "AllowLegacyDirectRegistration": false
}
```

Recommended rollout order after later phases: first enable `Enabled`, validate controlled existing companies, then separately enable `PublicSignupEnabled`.

## Verification evidence

- Main application build: succeeded with 0 errors.
- Standard regression run: 168 checks passed.
- Phase 4 test run against a disposable SQL database: 25 checks passed.
- Unique automated coverage across the run: 182 checks.
- Tested OTP generation/protection, wrong code, resend throttling, delivery rollback, no pre-signup company/trial creation, verified atomic signup, configured-default snapshot, verification consumption, UTC expiry boundary, three-day warning, legacy states, inactive/deleted user counting and concurrent final-slot creation.
- Enabled-signup HTTP smoke against a disposable migrated database:
  - registration page: 200;
  - HRMS theme rendered: yes;
  - antiforgery token rendered: yes;
  - invalid OTP request: 200 JSON with `success=false`;
  - companies/trials/pending rows after invalid request: `0/0/0`.
- Default-flag HTTP smoke:
  - login: 200;
  - Register: 404;
  - TrialLanding: 404;
  - unauthenticated TrialStatus: 302 to login.

The disposable SQL databases were removed after testing. No configured HRMS company/trial rows were changed. No real verification email was sent.

## Manual testing steps

Use a non-production database and test SMTP inbox.

1. Apply Phase 1 migrations, configure a restricted test SMTP account, and set `CompanyTrials:Enabled=true` plus `PublicSignupEnabled=true` only in the test environment.
2. Open `/Account/TrialLanding`, then Register. Confirm the page uses the existing HRMS navy/teal styling.
3. Send an OTP. Confirm no `Companies` or `CompanyTrials` row is created yet.
4. Try a wrong code, immediate resend, an expired code, and a fifth failed attempt. Confirm the documented limits.
5. Simulate SMTP delivery failure during resend. Confirm the old delivered code still verifies.
6. Verify the email, change it, and confirm verification is cleared. Verify again and submit the complete form.
7. Confirm exactly one company and one trial are created; the trial duration/user cap match the settings at submission time; the OTP row is consumed.
8. Replay the final submission. Confirm no second company/trial is created.
9. Sign in as the new company. Because it has no verified ERP mapping, confirm HR pages direct the admin to API Config rather than another tenant's ERP data.
10. Configure the mapping, then test active, exactly-at-expiry, expired, paid-active, paid-expired, legacy and suspended states.
11. Create users through both Users and the employee-linked Create User flow. At the final slot, submit both concurrently and confirm only one succeeds.
12. Confirm inactive users count toward the allowance; soft-deleted users do not; lowering the allowance preserves current users but blocks additions.
13. Return both flags to false after the controlled test.

## Remaining dependency

Phase 5 must implement the separate super-admin management UI, upgrade requests, paid activation/renewal, protected SMTP settings and administrative audit/concurrency behavior. Existing email configuration is not exposed by these pages, but moving it to the protected platform settings workflow remains Phase 5 work.
