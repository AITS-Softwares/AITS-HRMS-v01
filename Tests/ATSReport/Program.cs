using Erp_Aits.Models;
using Erp_Aits.Services;
using Erp_Aits.Controllers;
using Microsoft.AspNetCore.Razor.Hosting;

var count = 0;
void Check(bool value, string label) { if (!value) throw new Exception(label); count++; Console.WriteLine("PASS: " + label); }
var candidateView = new RazorCompiledItemLoader().LoadItems(typeof(HRController).Assembly)
    .Single(item => item.Identifier == "/Views/HR/ATSCandidate.cshtml");
Check(candidateView.Type.BaseType?.GenericTypeArguments.SingleOrDefault() == typeof(List<ATSCandidate>),
    "ATS candidate view accepts candidate records rather than attendance records");
void Reject(Action action, string label) { try { action(); } catch (InvalidOperationException) { Check(true, label); return; } throw new Exception(label); }
var json = """{"message":{"columns":[{"fieldname":"candidate","label":"Candidate"},{"fieldname":"applied_job","label":"Applied Job"},{"fieldname":"candidate_status","label":"Candidate Status"},{"fieldname":"ats_score","label":"ATS Score"},{"fieldname":"custom_result","label":"Custom Result"}],"result":[{"candidate":"ERP-CAND-1","applied_job":"Developer","candidate_status":"Applied","ats_score":72.5,"custom_result":"<b>Original</b>"},["ERP-CAND-2","Designer","Rejected",90,"Other"],["ERP-CAND-3","Developer","Applied",null,"Unscored"]]}}""";
var model = new ATSResumeAnalysisReport();
string? requested = null;
await new ATSResumeAnalysisService(url => { requested = url; return Task.FromResult(json); }).ReadAsync(model);
Check(requested!.Contains("frappe.desk.query_report.run?report_name=ATS%20Resume%20Analysis%20Report") && requested.Contains("filters=%7B%7D") && requested.Contains("ignore_prepared_report=true"), "Authoritative live ERP report requested with default filters");
Check(model.Loaded && model.Rows.Count == 3 && model.Rows[0][0] == "ERP-CAND-1", "ERP candidate identifiers preserved without local SQL IDs");
Check(model.Rows[0][3] == "72.5" && model.Rows[2][3] == "", "Fractional and absent ATS scores preserved without calculated replacements");
Check(model.Columns[4].Label == "Custom Result" && model.Rows[0][4] == "<b>Original</b>", "Additional ERP columns preserved as text");
Check(model.Rows[1][0] == "ERP-CAND-2" && model.Statuses.SequenceEqual(new[] { "Applied", "Rejected" }), "Array rows and status options parsed");
model.Job = "developer"; model.Status = "applied"; model.MinScore = 72.5m;
ATSResumeAnalysisService.ApplyFilters(model);
Check(model.Rows.Count == 1 && model.Rows[0][0] == "ERP-CAND-1", "Combined filters use stored ATS score including decimal threshold boundary");
model = new();
await new ATSResumeAnalysisService(_ => Task.FromResult("""{"message":{"columns":[],"result":[]}}""")).ReadAsync(model);
Check(model.Loaded && model.Rows.Count == 0, "Empty ERP report stays empty with no local fallback");
Reject(() => ATSResumeAnalysisService.Parse(model, "{}"), "Missing report is an error, not empty success");
Check(!model.Loaded && model.Rows.Count == 0, "Failed parse clears previous report state");
Reject(() => ATSResumeAnalysisService.Parse(model, """{"message":{"prepared_report":true}}"""), "Queued report is an explicit error");
Reject(() => ATSResumeAnalysisService.Parse(model, """{"message":{"columns":[],"result":[{}]}}"""), "Rows without columns rejected");
Reject(() => ATSResumeAnalysisService.Parse(model, """{"message":{"columns":[],"result":[12]}}"""), "Unsupported row shape rejected");
model = new() { MinScore = 101 };
var called = false;
try { await new ATSResumeAnalysisService(_ => { called = true; return Task.FromResult(json); }).ReadAsync(model); throw new Exception("Invalid score accepted"); }
catch (InvalidOperationException) { Check(!called, "Invalid score rejected before network call"); }
model = new() { Job = "Developer" };
Reject(() => ATSResumeAnalysisService.ApplyFilters(model), "Unavailable filter column is reported instead of silently ignored");
try { await new ATSResumeAnalysisService(_ => Task.FromException<string>(new Exception("ERP unavailable"))).ReadAsync(new()); throw new InvalidOperationException("Failure hidden"); }
catch (Exception ex) when (ex.Message == "ERP unavailable") { Check(true, "ERP connection failure propagates without local data fallback"); }
Console.WriteLine($"{count} ATS report checks passed. No live database calls or writes.");
