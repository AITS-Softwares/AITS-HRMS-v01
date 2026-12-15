# Company trials and company isolation — Phase 2 identity report

Completed: 7 December 2026  
Scope: validated tenant identity, request authorization, session transitions, private static-file blocking, and separate platform authentication plumbing

## Delivered

- A request-scoped, database-revalidated `CompanyContext` containing company, actor, role, access state, authorization revision, and verified ERP mapping metadata.
- Membership revalidation for every controller request. Missing, inactive, deleted, moved, mismatched, on-leave, and suspended identities fail closed.
- Exact anonymous-route policy and default tenant authentication for all other controller routes.
- Server-side `IPageAccessService` enforcement for regular users. Company administrators retain full page permissions only inside their validated company boundary.
- Separate named Super Admin cookie scheme with database security-stamp validation. No platform administrator or public registration was created.
- Namespaced, HTTP-only, strict SameSite HRMS session cookie.
- Safe login transitions that clear old company/user/employee/role session state.
- User login now requires active membership in an active company.
- Legacy direct company registration disabled in both middleware and controller. CRM-style OTP signup remains for Phase 4.
- `/uploads` blocked before static-file handling for both GET and HEAD requests. Existing files remain on disk for reviewed migration in Phase 3.
- Consistent HTML redirects and JSON 401/403 responses.

## Important boundaries

- The resolver records ERP mapping state, but Phase 3 will make verified mapping mandatory for HR business operations and secure both ERPNext client paths.
- Trial state is resolved using database UTC time, but full expired-trial route enforcement and permitted upgrade/status routes belong to Phase 4.
- The Super Admin cookie/security-stamp foundation exists, but its controller, login UI, provisioning helper, and administration pages belong to Phase 5.
- This phase does not claim record-level isolation inside HR/ERPNext/legacy SQL modules; that is Phase 3.
- Existing users without `CompanyId` can no longer establish a valid user session. Their ownership must be reviewed rather than guessed.

## Verification results

- Main application build succeeded with zero errors. The project still reports its existing nullable/model warnings.
- 24 company-access checks passed, including a disposable two-company SQL fixture.
- Tested forged company ID, inactive user, moved user, on-leave user, suspended company, active trial, and verified ERP mapping behavior.
- Tested exact anonymous routes, HTML redirect, JSON 401/403, permission normalization, and mutation permission behavior.
- Tested private upload blocking and normal static asset access.
- Existing suites passed:
  - App Search: 14 checks.
  - Employee Master: 22 checks.
  - Attendance Report: 17 checks.
  - Payroll Actions: 46 checks.
  - Performance: 16 checks.
  - ATS Report: 15 checks.
- Local HTTP smoke test passed for login 200, anonymous business redirect, registration 404, anonymous JSON mutation 401, and existing upload GET/HEAD 404.
- All disposable databases and the local application process were removed/stopped after testing.

## Manual testing steps

1. Apply the approved Phase 1 migrations to a restored test database, not production.
2. Assign two test companies and test users using reviewed ownership evidence.
3. Start HRMS in Development with trial/public-signup flags disabled.
4. Verify `/Account/Login` loads and `/Account/Register` returns 404.
5. Verify an anonymous HTML business page redirects to `/Account/Login`.
6. Verify an anonymous JSON or POST business request returns 401 JSON.
7. Log in as Company A administrator and confirm Company A pages open.
8. Change the session/test identity to Company B without changing membership and confirm it is rejected and cleared.
9. Disable, delete, move, or mark a test user on leave; confirm the existing session is rejected on its next request.
10. Suspend the test company; confirm its existing session cannot use business endpoints.
11. Log in as a restricted user and verify permitted pages succeed while direct forbidden routes return 403/Access Denied.
12. Request a known file under `/uploads` using GET and HEAD; both must return 404 with no-store headers.
13. Confirm a tenant cookie cannot authenticate `/SuperAdmin`, and no Super Admin account exists by default.

Public signup and multi-company production use remain blocked pending Phase 3 record, ERPNext, cache, file, communication, and job isolation.
