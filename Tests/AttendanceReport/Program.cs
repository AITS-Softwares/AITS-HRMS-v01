using Erp_Aits.Models;
using Erp_Aits.Services;
using Newtonsoft.Json.Linq;

var checks = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception(label); checks++; Console.WriteLine("PASS: " + label); }
void Reject(Action action, string label) { try { action(); } catch (InvalidOperationException) { Check(true, label); return; } throw new Exception(label); }
AttendanceReportViewModel Model() => new() { Month = 10, Year = 2026, Company = "Company A" };
var model = Model(); model.Employee = "EMP-1"; model.Department = "R&D"; model.Branch = "HQ";
model.GroupBy = "Department"; model.SummarizedView = true; model.IncludeCompanyDescendants = false;
var filters = ErpNextAttendanceReport.Filters(model);
Check(filters["company"]?.ToString() == "Company A" && filters["filter_based_on"]?.ToString() == "Month", "Required ERP report company and date mode included");
Check(filters["month"]!.Value<int>() == 10 && filters["year"]!.Value<int>() == 2026, "Selected month and year forwarded");
Check(filters["employee"]?.ToString() == "EMP-1" && filters["department"]?.ToString() == "R&D" && filters["branch"]?.ToString() == "HQ", "All employee filters forwarded");
Check(filters["group_by"]?.ToString() == "Department" && filters["summarized_view"]!.Value<int>() == 1 && filters["include_company_descendants"]!.Value<int>() == 0, "Grouping, summary and descendant switches respected");
var bad = Model(); bad.Month = 13; Reject(() => ErpNextAttendanceReport.Filters(bad), "Invalid month rejected before request");
bad = Model(); bad.Company = ""; Reject(() => ErpNextAttendanceReport.Filters(bad), "Missing company rejected");
bad = Model(); bad.GroupBy = "Employee"; Reject(() => ErpNextAttendanceReport.Filters(bad), "Unsupported grouping rejected");
var json = """{"message":{"columns":[{"fieldname":"employee","label":"Employee"},{"fieldname":"01-10-2026","label":"1 Thu"}],"result":[{"employee":"EMP-1","01-10-2026":"HD/P"},{"employee":"EMP-2","01-10-2026":"WO"}]}}""";
string? requested = null;
await new ErpNextAttendanceReport(url => { requested = url; return Task.FromResult(json); }).ReadAsync(model);
Check(requested!.Contains("frappe.desk.query_report.run") && requested.Contains("ignore_prepared_report=true"), "Live ERP report endpoint used without prepared snapshot");
Check(model.Loaded && model.Rows.Count == 2 && model.Rows[0][1] == "HD/P" && model.Rows[1][1] == "WO", "Half days and weekly offs preserved from ERP report");
Check(model.ReadAtUtc.HasValue && model.Columns[1].Field == "01-10-2026", "ERP date column keys and read timestamp preserved");
ErpNextAttendanceReport.Parse(model, """{"message":{"columns":[{"fieldname":"total_present","label":"Total Present"}],"result":[[1.5]]}}""");
Check(model.Rows[0][0] == "1.5", "Array report rows retain fractional summary totals");
ErpNextAttendanceReport.Parse(model, """{"message":{"columns":[],"result":[]}}""");
Check(model.Loaded && model.Rows.Count == 0, "Successful empty report distinguished from failure");
Reject(() => ErpNextAttendanceReport.Parse(model, "{}"), "Malformed response is not shown as empty data");
Check(!model.Loaded, "Failed response clears loaded state");
Reject(() => ErpNextAttendanceReport.Parse(model, """{"message":{"prepared_report":true}}"""), "Queued report is not shown as empty");
var pages = new List<int>();
var names = await new ErpNextAttendanceReport(url => {
    var second = url.Contains("limit_start=500"); pages.Add(second ? 500 : 0);
    var rows = new JArray(Enumerable.Range(second ? 500 : 0, second ? 1 : 500).Select(i => new JObject { ["name"] = "Company " + i }));
    return Task.FromResult(new JObject { ["data"] = rows }.ToString());
}).LinksAsync("Company");
Check(names.Count == 501 && pages.SequenceEqual(new[] { 0, 500 }), "Company options paginate beyond first page");
try { await new ErpNextAttendanceReport(_ => Task.FromException<string>(new Exception("ERP unavailable"))).ReadAsync(Model()); throw new InvalidOperationException("Failure hidden"); }
catch (Exception ex) when (ex.Message == "ERP unavailable") { Check(true, "ERP connection failure propagates for visible error reporting"); }
Console.WriteLine($"{checks} mocked report checks passed; no live ERPNext calls or writes.");
