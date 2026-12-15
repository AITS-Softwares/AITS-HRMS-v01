# Phase 1 — company trial and isolation schema

These scripts add schema only. They do not enable public signup, create a platform administrator, assign legacy data, copy ERPNext credentials, send notifications, or change application behavior.

## Execution order

Run against a restored/test copy first:

1. `Scripts/002_CompanyIsolation_Preflight.sql` — read-only report; archive the results.
2. `Scripts/003_AddCompanyTrialCore.sql`
3. `Scripts/004_AddCompanySignupVerification.sql`
4. `Scripts/005_AddPlatformAdministration.sql`
5. `Scripts/006_AddTenantErpMappings.sql`
6. `Scripts/007_AddIntegrationTenantOwnership.sql`
7. `Scripts/008_CompanyIsolation_PostMigrationValidation.sql` — read-only validation.

Run steps 3–7 a second time on the test copy to verify idempotency, then run step 8 again.

`Scripts/OPERATOR_CompanyOwnershipBackfillTemplate.sql` is documentation/template only. Running it unchanged performs no mutation. Use copied and reviewed statements only after ownership evidence is approved.

## Expected compatibility behavior

- Existing companies receive no `CompanyTrials` row and retain legacy access when Phase 2/4 code is added.
- Existing global ERPNext configurations retain `CompanyId = NULL` and cannot be used by the future tenant resolver until assigned by an operator.
- Existing integration rows receive `CompanyId = NULL` and `OwnershipState = Unresolved`.
- No existing company, user, business row, credential, or integration record is deleted.
- Default trial settings are 14 days and three app user accounts for future companies only.

## Required evidence before production execution

- Preflight and post-validation outputs from a restored copy.
- Company and user counts before/after.
- List of unresolved users and tenant-owned rows.
- Verified owner of any legacy ERPNext configuration.
- DBA review of constraints, indexes, permissions, backup, and rollback/recovery procedure.
- Confirmation that Data Protection keys will persist before encrypted platform/ERP settings are used.

Do not run production migrations or operator backfills as part of ordinary application startup.
