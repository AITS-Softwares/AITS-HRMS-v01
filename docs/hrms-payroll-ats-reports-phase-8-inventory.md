# Phase 8 — HRMS, Payroll and ATS report integration inventory

## Scope

Only reports already exposed by HRMS are included. Unrelated ERPNext Desk reports are excluded.

## Current report sources

| Area | Existing HRMS pages/actions | Current source | Integration state |
|---|---|---|---|
| HR | Employee, Attendance, Employee Analytics, leave/holiday summaries, onboarding, separation, performance and appraisal pages | Mixed local SQL and ERPNext resources | Must be inventoried per page; local pages must not silently become cross-tenant |
| Attendance | Monthly Attendance Sheet, Attendance, Shift Attendance, Employees Working on Holiday | ERPNext report/resource plus local HRMS views | `Monthly Attendance Sheet` already calls ERPNext with filters and dynamic columns |
| Payroll | Salary Register, Payroll Report, General Ledger, Accounts Payable/Receivable, Bank Remittance, Salary Payments, tax/PF/PT reports | ERPNext query reports, several with empty filters | Needs shared filters, mapped-company enforcement and dynamic rendering |
| ATS | ATS Resume Analysis Report, candidate and job-opening pages | ATS report service plus ERPNext/local paths | Resume analysis already parses dynamic columns; candidate/job pages need source classification |

## Existing reusable pieces

- `ErpNextAttendanceReport` parses ERPNext columns/rows and applies validated filters.
- `ATSResumeAnalysisService` parses dynamic ATS columns/rows and applies HRMS filters.
- `HRController.PayrollReportAsync` loads ERPNext report columns/results but currently has no shared filter model or common report renderer.
- `ErpNextRequestGuard` and `ErpNextService` enforce mapped-company boundaries.

## Phase 8 implementation order

1. Build a report catalog from the existing HRMS navigation/actions and classify each page as ERPNext resource, ERPNext query report, local SQL, or mixed.
2. Create one tenant-safe `HrmsErpReportService` for query-report execution, dynamic columns, rows, filter metadata, pagination and export.
3. Convert one prototype: **Salary Register**.
4. Reuse the prototype for Payroll reports, then Monthly Attendance Sheet, then ATS Resume Analysis.
5. Convert remaining HR/Payroll/ATS report pages one group at a time.
6. Add per-report tests for exact columns, filters, company isolation, empty/error responses and export.

## Current phase result

Inventory completed. No report behavior was changed in this inventory step. The first implementation target is Salary Register because it already returns ERPNext columns/results and exposes the broadest payroll filter set.
