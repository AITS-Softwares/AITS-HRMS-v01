# Project backlog

No open implementation items. All five items below were implemented on 15 December 2026.

Validation: C# and JavaScript syntax checks and source diff checks passed. Build, runtime, live ERPNext and database scenario verification remain deferred under PROJECT-DECISIONS.txt; completion below records implementation, not release validation.

- [x] **Connect Employee Lifecycle overview and complete navigation** (added 15 December 2026)
  - `HR/EmployeeLifecycle` returns a static view without loading business data. Onboarding, grievance and separation counts are hardcoded to zero; new hires, exits and training panels always show No data.
  - Load actual counts and period-specific records from ERPNext through the backend, including pagination where needed. Distinguish failed reads from genuine zero counts and empty results using plain client-facing wording.
  - Keep the Dashboard shortcut. Per the updated navigation preference, directly accessible overview pages do not need a Back to Dashboard button.
  - Connected the three View List buttons to dedicated hires, exits and training lists with editable period filters, sourced directly from ERPNext.
  - Replace the Daily Work Summary `#` placeholder with a working destination, or omit the link until one exists.
  - Align the remaining cards with the HRMS navy-and-teal design; the header already follows it.
  - Relevant code: `EmployeeLifecycle` in `Controllers/HRController.cs`; `Views/HR/EmployeeLifecycle.cshtml`.
  - Build and runtime testing remain deferred under the existing project decision.

Page review checklist: check ERPNext sync, appropriate back navigation, and consistency with the HRMS UI for every page supplied by the user. Directly accessible overview pages do not need Back to Dashboard buttons; retain parent/list navigation on child pages where useful.

- [x] **Fix Leave Applications sync pagination** (added 15 December 2026)
  - `HR/LeaveApplications` currently fetches only the latest 1,000 ERPNext Leave Applications before reconciling missing records.
  - Fetch every page before reconciling, so older records are not incorrectly marked deleted locally.
  - Skip missing-record cleanup if any page fails or returns an invalid response. Keep the previous records available and report the refresh failure in plain language.
  - Added complete-page validation before local writes and missing-record cleanup; large reconciliation sets use a temp table instead of exceeding SQL Server's parameter limit. Verification with more than 1,000 records, failed refreshes and actual deletions remains deferred.
  - Relevant code: `SyncLeaveApplicationsFromErpNext` in `Controllers/HRController.cs`.

- [x] **Sync Recruitment overview with ERPNext** (added 15 December 2026)
  - `HR/Recruitment` currently reads opening, applicant and accepted-offer counts, plus this week's interviews, from local SQL without refreshing from ERPNext.
  - Load these figures and interviews from ERPNext through the backend, handling pagination where needed.
  - Keep the existing UI and use plain client-facing error wording. Failed reads must not silently appear as zero counts or an empty interview schedule.
  - Relevant code: `Recruitment` in `Controllers/HRController.cs` and `Models/RecruitmentDashboardService.cs`.
  - Build and runtime testing remain deferred under the existing project decision.

- [x] **Fix Job Opening sync and navigation** (added 15 December 2026)
  - `HR/JobOpening` refreshes through `SyncRecruitmentFromErpAsync`, but its Job Opening fetch is capped at 1,000 records without pagination.
  - Fetch all pages and surface refresh failures in plain language instead of silently displaying outdated local data.
  - Add a Back to Recruitment button and make the Recruitment breadcrumb a link.
  - Add a visible status selector, including All statuses; the current page defaults to Open without exposing this filter.
  - Preserve the existing shared HRMS navy-and-teal recruitment theme.
  - Relevant code: `JobOpening`, `SyncRecruitmentFromErpAsync`, and `FetchErpNextDropdownOptionsAsync` in `Controllers/HRController.cs`; `Views/HR/JobOpening.cshtml`.
  - Build and runtime testing remain deferred under the existing project decision.

- [x] **Fix Job Offer sync, filters and back navigation** (added 15 December 2026)
  - `HR/JobOffer` refreshes through `SyncRecruitmentFromErpAsync`, but fetches at most 1,000 offers without pagination and silently ignores refresh failures.
  - Fetch all pages and report refresh failures in plain client-facing language.
  - Add Back to Recruitment navigation.
  - Align server filtering with the visible status selector: it initially displays All Status, while the server defaults to Awaiting Response, excluding Accepted and Rejected offers from client-side filtering.
  - Remove the obsolete duplicate filtering script and retain one working filtering/sorting implementation.
  - Preserve the shared HRMS navy-and-teal recruitment theme.
  - Relevant code: `JobOffer` and `SyncRecruitmentFromErpAsync` in `Controllers/HRController.cs`; `Views/HR/JobOffer.cshtml`.
  - Build and runtime testing remain deferred under the existing project decision.

- [ ] **Move HRMS to individual ERPNext identities and restricted background access** (deferred, 15 December 2026)
  - [ ] Phase 1 — Replace shared admin credentials with a restricted service account. Centralize role, employee and company checks using verified session mappings. Audit the HRMS actor, company, action, target and outcome.
  - [ ] Phase 2 — Use individual OAuth identities for employee actions, HR administration, approvals and payroll. Verify account links and native ERPNext attribution. Never fall back to service credentials for a denied user request.
  - [ ] Phase 3 — Reserve service credentials for scheduled jobs and background sync. Verify employee, manager and administrator access across companies, including reports, exports, searches, attachments and downloads.
