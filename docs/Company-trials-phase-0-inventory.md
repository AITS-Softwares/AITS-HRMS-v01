# Company trials and company isolation — Phase 0 inventory

Prepared: 7 December 2026  
Repository: `Erp_Aits` HRMS  
Phase status: complete as a source-level inventory and architecture decision record  
Runtime/database status: no application code, database, configured ERPNext site, or live data was changed or tested in this phase

## 1. Purpose and release boundary

This phase defines the security boundary that must exist before CRM-style trial signup can be enabled in HRMS. The CRM project is a behavioral reference for OTP signup, trials, subscriptions, upgrade requests, and platform administration. It is not an authorization implementation that can be copied wholesale into HRMS.

The release rule is fail-closed: every route, SQL operation, ERPNext operation, report, file, cache entry, integration, communication, and background task is tenant-protected unless it is on an explicit anonymous or platform-administration allowlist.

Public signup remains disabled until Phases 1–3 are implemented and the two-company isolation tests pass.

## 2. Confirmed codebase facts

| Finding | Evidence | Required response |
|---|---|---|
| The project has 31 controller source files and approximately 905 public action-like methods. | `Controllers/`; 729 are in `HRController.cs` and 19 more are in its performance partial. | Apply authorization centrally before controller execution, then secure module operations. Per-action ad hoc checks are not sufficient. |
| No controller currently uses `[Authorize]` or `[AllowAnonymous]`. | Source scan of `Controllers/*.cs`. | Introduce a default authenticated/fail-closed policy and a small named anonymous allowlist. |
| Session values currently carry `CompanyId`, `UserId`, `LoginType`, and role. | `AccountController.cs`. | Treat session values as claims to revalidate, not proof of membership or ownership. |
| Company registration immediately inserts a company. | `AccountController.Register`. | Replace with OTP verification followed by one atomic company-and-trial transaction. |
| The ERPNext connection is global. | `ApiConfigurationController` and `ErpNextConnectionResolver` use `ConfigurationId = 1`. | Replace with a company-owned mapping and connection revision. Do not clone the global credential to every company. |
| There are two broad ERPNext client paths plus controller-built requests. | `Infrastructure/ErpNext/ErpNextClient.cs`, `Models/ErpNextService.cs`, direct `HttpClient`/URL construction. | Make all paths consume the same validated tenant context and destination policy. |
| There are 91 `*Service.cs` model services; most combine local SQL and ERPNext behavior. | `Models/`. | Secure current SQL paths during migration; do not start a wholesale business-data migration in this assignment. |
| `HRController.cs` constructs many services manually. | `new ...Service(_connectionString)` calls. | Either inject tenant-aware services or pass an unforgeable tenant scope explicitly. No default company fallback. |
| Static files are served before session resolution. | `Program.cs`, `UseStaticFiles()` before `UseSession()`. | Move private material outside the static root and serve it through authorized endpoints. |
| Nine uploaded files (about 691 KiB) are currently under `wwwroot/uploads`. | Campaign, employee-referral, event, job-applicant, and travel-request folders. | Inventory and migrate private files; block direct static access. Do not silently delete existing files. |
| Plaintext application/integration secrets are present in tracked configuration. | `appsettings.json` source inspection. Values are intentionally omitted here. | Rotate exposed credentials and move secrets to protected/environment configuration before deployment. |
| Existing automated checks cover six areas. | `Tests/AppSearch`, `ATSReport`, `AttendanceReport`, `EmployeeMaster`, `PayrollActions`, `Performance`. | Preserve these and add company-access and company-isolation suites. |

## 3. Architecture decisions

These decisions are the contract for Phases 1–6.

### D01 — Authoritative company context

Create a scoped `ICompanyContext` resolved once per request. It contains:

- app `CompanyId`;
- actor type and actor ID;
- effective HRMS role/page permissions;
- access state (active trial, expired trial, active paid, expired paid, suspended, or legacy);
- mapped ERPNext site and exact ERPNext Company identifier;
- connection/configuration revision and permission revision.

The resolver re-reads active, non-deleted membership from SQL. A missing, invalid, inactive, deleted, moved, or mismatched identity fails closed. Company ownership enforcement is always active even when trial enforcement is disabled.

### D02 — ERPNext topology and mapping

The current code proves only that one global ERPNext connection is configured; it does not prove the production topology. HRMS will therefore support both shared and separate ERPNext sites with the same mapping model:

- one app company maps to one exact ERPNext Company on one configured site;
- a site URL may be shared, but credentials/configuration are owned and revisioned per app company;
- on a shared site, each credential must be restricted to its mapped ERPNext company;
- mapping is provisioned only through trusted platform administration;
- new signups are `Unmapped` and cannot access HR business modules until mapping verification succeeds;
- an app company cannot submit or change its own ERPNext mapping.

### D03 — ERPNext document classification

Every ERPNext DocType/method/report must be registered as one of:

1. `CompanyOwned`: it has an exact company field or an approved equivalent.
2. `ParentOwned`: ownership is resolved through an employee, parent document, job, payroll entry, or other company-owned record.
3. `GlobalReadOnly`: explicitly approved reference data only.
4. `PlatformOnly`: configuration or cross-company operation available only to the separate platform administrator.

Unregistered types, methods, reports, and global writes are denied. Initial global-read candidates are Country, Currency, UOM, and Salutation; each still requires field-level review before allowlisting. Company, Department, Designation, Employee, User, Workflow, Comment, File, and every HR/payroll/recruitment record are not global.

### D04 — SQL ownership

- Login email remains globally unique for the first release.
- `Companies`, company logins, users, role grants, communication settings, ERP mappings, subscriptions, upgrade requests, and audit entries use immutable app `CompanyId` ownership.
- Current local HR business tables are transitional. They require an exact validated company/ERP-company predicate and protected direct-ID writes until their module migrates fully to ERPNext.
- Child tables inherit ownership from a validated parent and use composite constraints where feasible.
- Ambiguous or unowned legacy rows are reported and quarantined; they are never assigned to the first company or copied to all companies.
- Permission definitions may remain global, but user grants and role assignments are company-owned.

### D05 — Authentication boundaries

- Tenant company/user authentication and `/SuperAdmin` authentication use separate schemes/cookies.
- Company `Admin` never implies platform administrator.
- There is no public Super Admin registration and no default credential.
- Tenant sessions are revalidated against current membership, company state, and authorization revision.
- Switching login types clears all old actor, employee, role, and company session values before establishing the new identity.

### D06 — Trials and access states

- Trial defaults are 14 days and three app user accounts, configurable by Super Admin and snapshotted at company creation.
- The cap counts non-deleted user accounts, including inactive accounts, and excludes the company administrator login.
- UTC database/server time controls expiry.
- Existing companies without trial rows retain legacy access; legacy activated companies without paid expiry retain legacy paid access; legacy paid limits remain unlimited until assigned.
- Suspension blocks business access without deleting data. Restoration does not bypass expiry.
- Login, logout, status, and permitted upgrade routes remain usable after expiry, but ownership validation still applies.

### D07 — New-company onboarding

Final verified signup starts the trial and creates the app company atomically. It does not provision an unrestricted ERPNext account. An unmapped company sees onboarding/trial/upgrade pages only. Trusted Super Admin mapping verification unlocks HR business access.

### D08 — Files

Private uploads, résumés, salary/payroll documents, health data, exports, and attachments live outside `wwwroot`. Downloads resolve the tenant-owned parent record on every GET/HEAD request, reject traversal, use private/no-store responses, and never trust a signed URL as ownership proof.

### D09 — Caching and Connections

Cache keys include app CompanyId, ERP site/company, connection revision, authorization revision, and actor scope where results differ by actor. Authorization happens before cached values are returned. Connections tokens include tenant and actor/session binding and are reauthorized on every request.

### D10 — Background work and communications

Jobs carry explicit company ID and resolve current credentials/access state when executing; they do not depend on `HttpContext`. Recipients, previews, attachments, histories, and sends are derived only from authorized records. Expired or suspended tenants cannot execute business jobs.

### D11 — UI

CRM page flow and behavior will be adapted, not visually copied. New registration, trial status, upgrade, and administration pages use the HRMS Manrope/Inter typography, current responsive components, and navy/teal palette. Navigation visibility mirrors server authorization but never replaces it.

### D12 — Deployment and secrets

Data Protection keys must persist across deployments/instances. SMTP, ERPNext, WhatsApp, GST, and platform settings secrets are protected; blank edits retain existing secrets, explicit clear is separate, and existing values are never returned or logged. Credentials currently present in source configuration must be rotated before release.

## 4. Reachable controller inventory and ownership rule

The rule in the final column applies to every action in the listed controller, including list, count, lookup, detail, create, edit, delete, bulk, import, export, sync, report, webhook, and AJAX actions. Direct submitted IDs/names must be ownership-checked server-side.

| Area | Controllers | Rule and Phase 3 test |
|---|---|---|
| Anonymous/account | `AccountController` | Only the explicit login, logout, trial landing, OTP-send, OTP-verify, final signup, trial status, and permitted upgrade endpoints may bypass normal business access. Signup endpoints are feature-flagged and rate-limited. Test anonymous and expired states. |
| Tenant user administration | `UsersController`, `PermissionsController` | Company-owned SQL records. All reads/writes/password/restore/role/grant operations require matching CompanyId; user creation shares the transactional cap service. Test Company A submitting Company B user/grant IDs. |
| Navigation/home/search | `HomeController`, `SearchController` | Results are filtered by page permission, tenant access state, and enabled/mapped modules. Search cannot reveal forbidden route names or record identifiers. |
| ERP connection/configuration | `ApiConfigurationController`, `ErpNextIntegrationController`, `MasterDataIntegrationController` | Company-owned verified configuration; no global ID 1 fallback. Super Admin provisions mappings; company admins can only use explicitly delegated connection operations. Test copied IDs, arbitrary URLs, and authorization-header forwarding. |
| Connections | `ConnectionsController` | Parent-owned ERP records; bind token to company, actor/session, site, ERP company, DocType, document name, and revision. Test copied token across companies/sessions. |
| HR/payroll/recruitment/performance | `HRController`, `HRController.Performance`, `HRController.WorkflowGuards`, `CompanyController`, `EmployeeHealthInsuranceController`, `EmploymentTypeController`, `PayrollEntryActionsController`, `WorkflowController`, `HrmsCommunicationController` | Company-owned or parent-owned according to the module ledger below. Direct document names, IDs, workflow actions, reports, uploads, syncs, and bulk operations require tenant predicates before data retrieval or mutation. Test lists, guessed IDs, mixed-company batches, submit/cancel/payment, reports, and files. |
| Retained CRM modules | `CallsController`, `CampaignsController`, `CustomersController`, `LeadsController`, `OpportunitiesController`, `TasksController`, `EventsController`, their lead/opportunity task/event controllers, `CommunicationSettingsController`, `WhatsAppSettingsController` | These remain reachable in the HRMS assembly and are company-owned SQL paths. Preserve them only if intentionally enabled; otherwise block their routes. Test direct IDs, recipients, histories, exports, attachments, scheduler, and settings. |

Default rule: any controller/action not explicitly covered by the final allowlists is denied until its ownership policy is registered.

## 5. HR module ledger

### Employees and master data

Covered services and actions include Employee, Branch, Department, Designation, Employee Grade, Employee Group, Employee Skill Map, Employee Onboarding/Template, Employee Separation, Employee Promotion, Employee Check-in, Employee Referral, Employee Grievance, Employee Feedback, Employee Health Insurance, Driver, Vehicle, Holiday List, and HR Settings.

Ownership rule: Employee and employee lifecycle documents are company-owned; child histories, education, skills, activities, attachments, comments, and linked app access are parent-owned. Master records are company-owned unless separately approved as global read-only. An ERPNext `Employee.company` value must equal the validated mapping identifier, not the app display name.

### Attendance, leave, shifts, and time

Covered services and actions include Attendance, Attendance Request, attendance tools/import/report, Employee Check-in, Shift Type/Request/Assignment/Schedule, roster, Holiday Attendance, Leave Application/Allocation/Policy/Period/Type/Block List/Encashment, Compensatory Leave Request, and Timesheet.

Ownership rule: documents with company fields are company-owned; documents without them resolve through the owned employee or parent. Bulk/import operations prevalidate every row and reject mixed-company input without unintended partial writes.

### Payroll, benefits, expenses, and accounting

Covered services and actions include Payroll Entry, Salary Slip/Register/Structure/Assignment/Component, Additional Salary, Employee Advance/Incentive/Benefit, Retention Bonus, Expense Claim/Type, Payment Entry, Journal Entry, Payroll Period/Settings, accounting dimensions, cost centers, accounts, tax/exemption, salary withholding, remittance, and payment actions.

Ownership rule: company-owned, with child rows parent-owned. Workflow, submit, cancel, salary-slip generation, bank entry, payout, and payment status require both ownership and the actor's current operation permission. Reports must be company-filtered at ERPNext, not after retrieval.

### Recruitment, ATS, training, and performance

Covered services and actions include Job Applicant/Opening/Offer/Requisition, Interview/Round/Feedback/Type, ATS Candidate/Job Opening/Resume Analysis, Staffing Plan, Appointment Letter/Template, Appraisal/Cycle/Template, Goal, KRA, Energy Point, Training Event/Program/Feedback/Result, and performance feedback.

Ownership rule: company-owned when the DocType has a company; otherwise parent-owned through the job, employee, staffing plan, or applicant relation. Résumés and analyses are private parent-owned data. Candidate/applicant identifiers never authorize access by themselves.

### Other retained business paths

Daily work summaries, calls, leads, customers, opportunities, campaigns, tasks, events, communications, WhatsApp settings/logs, and their attachments are company-owned. If product review decides these CRM remnants are not HRMS features, they will be blocked rather than left reachable and unscoped.

## 6. SQL storage classification

| Class | Examples found | Phase 1/3 treatment |
|---|---|---|
| App identity/security | `Companies`, `Users`, `Permissions`, `RolePermissions`, `UserPermissions`, `EmployeeAppAccess` | Retain in MSSQL. Require CompanyId on tenant-managed records and composite ownership checks. |
| Integration/configuration | `ErpNextApiConfigurations`, `IntegrationRecordMap`, `SyncAuditLog`, email/WhatsApp settings and logs | Retain as app metadata. Add CompanyId, revisions, protected secrets, scoped logs, and verified mappings. |
| Transitional HR business data | Employee, attendance, leave, shift, payroll, recruitment, appraisal, training, expense, payment, journal, and related child tables accessed by model services | Do not expand as a permanent duplicate store. Add/verify ownership for safe transition, reconcile, then migrate module-by-module to ERPNext per `PROJECT-DECISIONS.txt`. |
| Retained CRM/business remnants | Leads, customers, opportunities, calls, campaigns, tasks, events and recipient tables | Company-scope every active operation or disable the route/module. |
| New trial/platform metadata | Trials, pending signup verification, platform settings/admins, upgrade requests, audit history, tenant ERP mapping | Add through ordered idempotent Phase 1 migrations. |

All direct-ID `SELECT`, `UPDATE`, `DELETE`, restore, uniqueness check, count, join, import, and bulk operation must bind CompanyId server-side and check affected row counts. Nullable ownership is not release-ready.

## 7. ERPNext access inventory

The code currently accesses ERPNext through:

- `Infrastructure/ErpNext/IErpNextClient` and `ErpNextClient`;
- `Models/ErpNextService`;
- `ErpNextConnectionResolver`;
- `ErpNextMasterDataService` and `MasterDataIntegrationController`;
- `PerformanceErpNextData`, `ErpNextAttendanceReport`, `PayrollEntryActionsService`, `ErpNextApprovalWorkflows`, `WorkflowAppAccess`, and `ErpConnectionsService`;
- direct URL/payload construction throughout `HRController` and a few smaller controllers/services.

The observed DocType families include Company, Employee and child/lifecycle records, Attendance, Shift, Leave, Payroll Entry, Salary, Expense Claim, Payment Entry, Journal Entry, recruitment/ATS, appraisal/performance, training, Workflow, Comment, File, master/reference types, and report/method APIs.

Required enforcement contract:

- list/search/report requests include server-created company filters;
- direct name/ID reads are ownership-checked before returning content;
- creates derive company/parent identity from context;
- updates reject company/parent tampering;
- child, File, Comment, and workflow operations resolve the owned parent;
- URLs are relative to the resolved configured site and cannot send credentials to arbitrary hosts;
- unclassified DocTypes/methods/reports fail closed;
- configuration or mapping revision invalidates stale cache/tokens.

## 8. Cross-cutting inventory

| Surface | Current finding | Required implementation |
|---|---|---|
| Static/private files | `wwwroot/uploads` contains campaign, referral, applicant, event, and travel files, including PDF and SQL extensions. | Move private files to protected storage, preserve an operator migration ledger, and authorize every download. Review file type allowlists. |
| ERPNext files | Employee/master attachment upload/library/link actions exist. | Enforce parent ownership, ERPNext file privacy, mapped destination, and download authorization. |
| Caches | `ErpNextReadCache`, `PerformanceErpNextData`, `ErpConnectionsService`, payroll/workflow helpers cache data. | Tenant/site/company/revision/actor-aware keys; authorize before serving and invalidate on writes/config/permission changes. |
| Background jobs | `CampaignSchedulerService` is registered outside Development. | Carry company context, revalidate access at execution, scope records/recipients/credentials, and prevent default tenant behavior. |
| Communications | HRMS email and WhatsApp routes plus campaign delivery are present. | Scope settings, previews, history, recipients, templates, and attachments. Persist upgrade request before notification. |
| Logging/audit | File ERPNext audit logger and SQL sync/log tables exist. | Add CompanyId/actor/action correlation; exclude credentials, OTPs, and sensitive payloads. Tenant-facing logs remain scoped. |
| Page permissions | `IPageAccessService`/`PageAccessService` and other role checks exist. | Preserve them as operation permission checks layered after tenant ownership. |

## 9. Phase 1 schema inputs

Phase 1 must deliver ordered, idempotent migrations for:

1. `CompanyTrials` with UTC start/expiry, activation, paid plan/expiry, trial and paid user limits, and revision.
2. `PlatformSettings` with snapshotted trial defaults and configured upgrade plans.
3. `PendingCompanySignups` with protected OTP hash/payload, expiry, attempts, resend time, verification time, and one-time consumption semantics.
4. `PlatformAdmins` with password hash, security stamp, enabled state, and audit timestamps.
5. `CompanyUpgradeRequests` with one-open-request enforcement, requested plan/total users, message, delivery state, status, and revision.
6. `PlatformAuditHistory` with actor, company, action, before/after, reason, UTC time, and correlation metadata.
7. `PlatformEmailSettings` and optional GST lookup settings with Data Protection ciphertext and explicit-clear semantics.
8. `CompanyErpMappings`/company-owned ERP connection rows with exact ERP company identifier, site, protected credential reference, verified state, and configuration revision.
9. Necessary CompanyId columns, reviewed backfill support, indexes, unique/composite constraints, and quarantine reporting for active app tables.

The existing global ERPNext configuration can be migrated only to a verified owning company by an operator. It is never duplicated automatically.

## 10. Phase 0 verification performed

This phase used source-only checks; it intentionally did not connect to SQL Server, ERPNext, SMTP, WhatsApp, or other live services.

- Located and read `PROJECT-DECISIONS.txt`.
- Compared CRM trial/platform source, database scripts, views, and tests with HRMS counterparts.
- Enumerated controller files and action-like methods.
- Enumerated model services and SQL/ERPNext access indicators.
- Located global ERPNext configuration and direct client/service construction.
- Reviewed middleware order, session handling, authorization attributes, caches, background jobs, communication paths, and existing tests.
- Inspected static upload locations and counted existing files without opening or changing their contents.
- Inspected configuration keys for secret-storage risk without copying secret values into this document.

## 11. Manual review/test steps for this phase

1. Open this document and confirm the decisions in section 3, especially trusted Super Admin mapping and unmapped-company onboarding.
2. Confirm that supporting both shared and separate ERPNext sites is acceptable; no live topology assumption was made.
3. Confirm that retained CRM modules inside HRMS should either be company-scoped or deliberately blocked.
4. Confirm the initial global reference-data policy: deny by default, with only reviewed read-only types allowlisted.
5. Verify no application behavior changed: `git diff --stat` should show only this documentation file.
6. Verify no database script was added or executed and no application/test project file changed.
7. Before any deployment, rotate the credentials currently stored in source configuration; do not reuse them in the new protected settings.

## 12. Phase 0 exit and Phase 1 gate

Phase 0 is complete for source-level planning. Phase 1 may start after this document is accepted. Phase 1 will change only schema/migration assets and their focused migration verification; it will not enable public signup or claim tenant isolation is complete.

The release remains blocked until Phases 1–3 are implemented and two-company isolation evidence exists for every enabled module.
