# ATS integration

Implemented 15 December 2026. Build and live verification remain deferred under the existing project decision.

- Smart ATS counts and the Job Opening/Candidate lists read the configured ERPNext ATS DocTypes. Lists fetch every page and do not fall back to independent SQL records on failure.
- New job openings and candidates are saved to ERPNext. New detail links carry the exact ERPNext name in `erpId` and fetch that document directly.
- Existing SQL records were not deleted or automatically imported. Their existing numeric detail links remain readable. Reconciliation/import of those historical records is separate from this change; they are not mixed into the ERPNext lists or counts.
- `ATSDataService` maps the app's fields to their snake-case names in the custom ATS DocTypes. Required read fields are `name` and `job_title` for jobs, and `name` and `candidate_name` for candidates. Create operations inspect DocType metadata and reject unsupported supplied fields instead of silently dropping them. The configured API identity needs access to the ATS documents and the corresponding field definitions.
- ATS scores and parser state are supplied by the server. Candidate workflow status is displayed separately from ATS score. Resume analysis remains based on the existing ERPNext report.
- Resume uploads use private ERPNext files. Downloads first resolve the authorized candidate and accept only file paths on the configured site, with a 20 MB size limit.
- ATS endpoints enforce app page access; create/upload operations require edit access. No company mappings or credentials were changed.
- List filters and report filters update without page navigation. All fields are visible, with no Search button. Client-facing errors omit backend details.

Static validation: C# syntax, JavaScript syntax, and source diff checks. Pending live checks include the installed custom DocType fields, create hooks/scoring, private resume attachments, access permissions, historical record reconciliation, and report results.
