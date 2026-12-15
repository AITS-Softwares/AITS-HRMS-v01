# Phase 3 — ERPNext, SQL, cache and attachment isolation

Completed: 7 December 2026

## Outcome

Phase 3 establishes a fail-closed company boundary around the currently enabled HRMS integration paths. ERPNext credentials are no longer resolved from global configuration `Id = 1`; each request must have a validated company context and a verified company-owned ERP mapping. Paths whose legacy SQL ownership is unresolved remain unavailable instead of being exposed to a second company.

## Implemented

- Replaced the global ERP configuration resolver with a request-scoped resolver that joins `CompanyErpMappings` to its company-owned `ErpNextApiConfigurations` record.
- Removed the global/fallback ERP connection behavior. Missing, disabled, stale or unverified mappings fail closed.
- Restricted both ERP client implementations to relative `/api/...` paths on the resolved site. Absolute, scheme-relative, traversal and non-API destinations are rejected before credentials are sent.
- Added ERP response ownership validation. Responses carrying a different `company`, or a different ERPNext `Company` record, are rejected.
- Changed API Config to company-specific create/update/test behavior. Testing verifies both the API identity and the exact mapped ERPNext Company before activating the mapping.
- Added the exact ERPNext Company field to the existing HRMS-styled API Config page.
- Added company, configuration revision, mapping revision and authorization revision to ERP cache and operation scopes.
- Bound Connections tokens to company, ERP company, actor/session, authorization revision and configuration revision, with reauthorization on use.
- Tenant-scoped payroll and approval concurrency gates.
- Constrained Users CRUD/status/email checks and page-permission assignment targets to the signed-in company.
- Restricted ERP configuration, Users and Permissions management to company administrators.
- Disabled unresolved legacy CRM/communications SQL controllers, the global SQL dashboard, and CampaignScheduler background execution by default. Their navigation entries are filtered. They may not be enabled until their ownership work is completed.
- Preserved private `/uploads` blocking from Phase 2.

## Default safety switches

```json
"CompanyIsolation": {
  "EnableLegacyUnscopedModules": false,
  "EnableLegacyCampaignScheduler": false,
  "EnableLegacyUnscopedDashboard": false
}
```

These switches are intentionally false. Enabling them is not part of the release path and would require completing and testing the corresponding ownership implementation first.

## Verification evidence

- Main application build: succeeded with 0 errors. The project still reports 2,967 existing compiler warnings.
- Automated suites: 153 checks passed.
  - AppSearch: 14
  - ATSReport: 15
  - AttendanceReport: 17
  - CompanyAccessChecks: 23
  - EmployeeMaster: 22
  - PayrollActions: 46
  - Performance: 16
- HTTP smoke checks:
  - Login: 200
  - Direct registration: 404
  - Direct private upload URL: 404
  - Anonymous HR page: 302 to login
  - Anonymous JSON mutation: 401

No live ERPNext requests, emails, payroll actions or customer-data test writes were performed.

## Operator prerequisite

Apply and review the Phase 1 migrations, then assign and verify each existing ERP configuration using reviewed ownership evidence. Do not duplicate the old global configuration across companies. Until a company mapping is verified, its administrator can reach API Config but its ERP-backed business modules remain blocked.

## Manual test sequence

1. Sign in as Company A admin and open API Config.
2. Enter Company A's ERP site, restricted API credentials and exact ERPNext Company name; save and test the mapping.
3. Confirm Company A can open an ERP-backed HR page.
4. Sign in as Company B before configuring it; confirm HR pages redirect to Company B's API Config and never use Company A's credentials.
5. Configure Company B with its own verified mapping; confirm its HR results contain no Company A records.
6. Copy a Company A Connections URL into Company B's session; confirm it is rejected.
7. As Company A, submit Company B user IDs to Users edit/delete/toggle and Permissions endpoints; confirm no row is changed.
8. Confirm legacy CRM pages and direct `/uploads/...` paths return 404.

## Release position

Phase 3 is complete with unresolved legacy modules deliberately blocked. Public signup remains disabled. Phase 4 must add OTP signup, access-state enforcement/UI and transactional user caps before trial behavior can be enabled.
