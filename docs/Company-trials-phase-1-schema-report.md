# Company trials and company isolation — Phase 1 schema report

Completed: 7 December 2026  
Scope: database migrations, preflight/reconciliation support, and schema verification only

## Delivered

- Read-only company-isolation preflight.
- Trial/subscription core schema with legacy compatibility.
- OTP signup-verification schema with one-time consumption support.
- Separate platform administrator, settings, audit, upgrade-request, SMTP, and GST settings schema.
- Company-owned ERPNext configuration and exact ERP company mapping schema.
- Explicit `Resolved`, `Unresolved`, and `Quarantined` ownership states for integration records.
- Read-only post-migration validation.
- A non-executing operator backfill template.
- Execution order and DBA handoff notes.

No application behavior, signup flag, trial enforcement, platform account, or company mapping was enabled.

## Configured-database preflight

The preflight was run read-only against the configured `Erp` database:

- 1 existing company;
- 9 users, including 5 with unresolved `CompanyId`;
- no duplicate normalized company or active-user email was reported;
- 1 legacy global ERPNext configuration requiring verified operator assignment;
- 10 integration record-map rows and 2 sync-audit rows requiring ownership review;
- existing tenant columns also contain unresolved CRM/settings/log rows.

The configured database was checked after the preflight. `CompanyTrials` and `Companies.PlatformRevision` are still absent, confirming no migration was applied to it.

## Automated migration verification

### Synthetic legacy-data database

The complete migration sequence was applied twice to a disposable database seeded with:

- one existing company;
- one mapped and one unmapped user;
- one global ERPNext configuration;
- one integration record and one sync-audit record.

Results:

- both migration passes succeeded;
- post-migration validation succeeded;
- existing company and user counts were unchanged;
- no existing company received a trial row;
- the legacy ERPNext configuration remained unassigned;
- legacy integration rows remained `Unresolved`;
- no invalid ownership-state combinations were produced.

### Actual HRMS schema clone

SQL Server created and verified a schema-only clone of the current `Erp` database. The complete migration sequence was applied twice to the clone.

Results:

- both migration passes succeeded against the full current HRMS schema;
- post-migration validation succeeded;
- the clone was removed after verification;
- the source `Erp` database was not modified.

## Required operator work before production migration

1. Back up the target database and test the scripts on a current restored copy.
2. Review the five users without company ownership.
3. Review tenant ownership for CRM/settings/log tables reported by preflight.
4. Establish the verified owner of the legacy ERPNext configuration.
5. Decide whether ambiguous rows are assigned using evidence or quarantined.
6. Run the migration sequence twice on the restored copy and archive validation output.
7. Do not enable application access to unresolved integration rows.

Phase 2 may use this schema, but public signup and multi-company business access remain blocked until identity and complete data-path isolation are implemented and tested.
