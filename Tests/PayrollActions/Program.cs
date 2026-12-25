using Erp_Aits.Controllers;
using Erp_Aits.Infrastructure.ErpNext;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

var passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAILED: " + name); Console.WriteLine("PASS: " + name); passed++; }
var listRequests = new List<string>();
var payrollList = await new PayrollEntryListReader(url =>
{
    listRequests.Add(Uri.UnescapeDataString(url));
    if (listRequests[^1].Contains("\"workflow_state\""))
        throw ErpNextErrorFormatter.ToException(System.Net.HttpStatusCode.ExpectationFailed,
            """{"exception":"frappe.exceptions.DataError: Field not permitted in query: workflow_state"}""");
    return Task.FromResult(url.Contains("limit_start=1") ? "{\"data\":[]}" :
        """{"data":[{"name":"PR-1","company":"Company A","status":"Draft","docstatus":0}]}""");
}).ReadAsync();
Check(payrollList.Count == 1 && listRequests.Count == 3
    && listRequests.Skip(1).All(url => !url.Contains("\"workflow_state\"") && url.Contains("\"company\"") && url.Contains("\"error_message\"")),
    "Payroll lists tolerate a missing workflow field without dropping company scope or other processing fields");
foreach (var failure in new[]
{
    ErpNextErrorFormatter.ToException(System.Net.HttpStatusCode.Forbidden, "Permission denied"),
    ErpNextErrorFormatter.ToException(System.Net.HttpStatusCode.ExpectationFailed,
        """{"exception":"frappe.exceptions.DataError: Field not permitted in query: company"}""")
})
{
    var requests = 0;
    try
    {
        await new PayrollEntryListReader(_ => { requests++; throw failure; }).ReadAsync();
        throw new Exception("Read failure was hidden");
    }
    catch (ErpNextApiException ex) when (ReferenceEquals(ex, failure))
    { Check(requests == 1, "Payroll list does not weaken permissions or remove required fields after a failure"); }
}
Check(ErpNextReadFailure.Describe(new ErpNextApiException("missing", System.Net.HttpStatusCode.NotFound), "ATS Candidate")
    .Contains("required module"), "Missing ATS modules produce installation guidance rather than a misleading empty list");
Check(ErpNextReadFailure.Describe(new ErpNextApiException("denied", System.Net.HttpStatusCode.Forbidden), "Payroll Entry")
    .Contains("permissions"), "Read permission failures identify the new ERPNext account permissions");
Check(PayrollEntryActionsService.ValidateSelection([" A ", "A", "B"]).SequenceEqual(new[] { "A", "B" }), "Duplicate selected IDs processed only once");
try { PayrollEntryActionsService.ValidateSelection([]); throw new Exception("Empty selection accepted"); } catch (InvalidOperationException) { Check(true, "Empty selection rejected"); }
Check(PayrollEntryActionsController.CsvCell("=SUM(A1)") == "\"'=SUM(A1)\"", "Export neutralizes spreadsheet formulas");
Check(PayrollEntryActionsController.CsvCell("A,\"B\"") == "\"A,\"\"B\"\"\"", "Export escapes commas and quotes");
Check(typeof(PayrollEntryActionsController).GetMethod("Execute")!.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true), "Bulk changes require antiforgery validation");
Check(typeof(HRController).GetMethod(nameof(HRController.SalarySlipAction))!.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true), "Salary Slip submit, cancel, and delete require antiforgery validation");
var salarySlipActionMethod = typeof(HRController).GetMethod(nameof(HRController.SalarySlipAction))!;
Check(salarySlipActionMethod.GetCustomAttributes(typeof(RouteAttribute), true).Cast<RouteAttribute>().Single().Template == "HR/SalarySlipAction", "Salary Slip document name is posted as a query/form value instead of a slash-containing route segment");
var normalizeErpName = typeof(HRController).GetMethod("NormalizeErpDocumentName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
Check((string)normalizeErpName.Invoke(null, ["Sal Slip%252FHR-EMP-00135%252F00001"])! == "Sal Slip/HR-EMP-00135/00001", "Double-encoded Salary Slip names are normalized before ERPNext lookup");
Check(typeof(HRController).GetMethod(nameof(HRController.KeepPayrollEntryEmployees))!.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true), "Payroll employee selection requires antiforgery validation");
Check(typeof(ApprovalWorkflowPanel).GetProperty(nameof(ApprovalWorkflowPanel.CanSelectPayrollEmployees)) != null, "Approval panel can narrowly authorize Payroll Entry employee selection");
var updateSalaryComponent = typeof(HRController).GetMethod(nameof(HRController.UpdateSalaryComponent))!;
Check(updateSalaryComponent.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true), "Salary Component updates require antiforgery validation");
var buildSalaryComponentAccounts = typeof(HRController).GetMethod("BuildSalaryComponentAccounts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
var componentAccounts = (JArray)buildSalaryComponentAccounts.Invoke(null, [new[] { "Company A" }, new[] { "Expense - A" }])!;
Check(componentAccounts.Count == 1 && componentAccounts[0]?["company"]?.ToString() == "Company A" && componentAccounts[0]?["account"]?.ToString() == "Expense - A", "Salary Component account rows preserve Company and Account");
try
{
    buildSalaryComponentAccounts.Invoke(null, [new[] { "Company A" }, new[] { "" }]);
    throw new Exception("Incomplete Salary Component account row accepted");
}
catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
{
    Check(true, "Incomplete Salary Component account rows are rejected before ERPNext update");
}
var frappeError = ErpNextErrorFormatter.Parse("ERPNext returned 417: {\"exception\":\"frappe.exceptions.ValidationError: Duplicate salary slip\",\"exc_type\":\"ValidationError\",\"_server_messages\":\"[\\\"{\\\\\\\"message\\\\\\\":\\\\\\\"Salary Slip already exists for <strong>HR-EMP-00107</strong><br><br>Reference: <a href='x'>SAL-1</a>\\\\\\\",\\\\\\\"title\\\\\\\":\\\\\\\"Duplicate Entry\\\\\\\"}\\\"]\"}");
Check(frappeError.Title == "Duplicate Entry" && frappeError.ExceptionType == "ValidationError" && frappeError.Message.Contains("HR-EMP-00107") && frappeError.Message.Contains("Reference: SAL-1"), "ERPNext validation title, type, and complete message are preserved");
var zeroSlip = JObject.Parse("{\"employee\":\"HR-EMP-00135\",\"salary_structure\":\"ummu\",\"gross_pay\":0,\"total_deduction\":0,\"payment_days\":0,\"absent_days\":31,\"earnings\":[],\"deductions\":[]}");
var zeroSlipIssue = SalarySlipAccountingValidator.FindIssue(zeroSlip);
Check(zeroSlipIssue != null && zeroSlipIssue.Contains("zero payment days") && zeroSlipIssue.Contains("Salary Structure ummu"), "Zero-value Salary Slip is blocked before JV submission with an actionable explanation");
var payableSlip = JObject.Parse("{\"employee\":\"HR-EMP-00135\",\"gross_pay\":1000,\"total_deduction\":0,\"payment_days\":31}");
Check(SalarySlipAccountingValidator.FindIssue(payableSlip) == null, "Non-zero Salary Slip can continue to ERPNext JV submission");

var permissions = new PayrollEntryPermissions(new ConfigurationBuilder().Build(), NullLogger<PayrollEntryPermissions>.Instance);
var context = new DefaultHttpContext(); context.Features.Set<ISessionFeature>(new SessionFeature());
Check(!(await permissions.GetAsync(context)).CanEdit, "Signed-out callers cannot edit payroll");
context.Session.SetString("UserId", "7");
Check(!(await permissions.GetAsync(context)).CanDelete, "Regular caller without company mapping cannot delete payroll");
context.Session.SetString("UserRole", "Admin");
context.Items[CompanyContext.HttpContextItemKey] = new CompanyContext(1, "Local Company", "User", 7,
    "actor@example.test", "Admin", false, CompanyAccessState.Legacy, DateTime.UtcNow, null, null, 1,
    "https://erp.example.test", "Mapped ERP Company", 1, true);
Check((await permissions.GetAsync(context)).Company == "Mapped ERP Company", "Payroll permissions use mapped ERP company rather than local company name");
Check((await permissions.GetAsync(context)).CanEdit, "Administrator payroll access recognized without live database reads");

Check(Uri.UnescapeDataString(PayrollEntryActionsService.SalarySlipFilters("PR/1 & 2")) ==
    """[["payroll_entry","=","PR/1 & 2"]]""", "Salary Slip lookup keeps the payroll filter nested and preserves the entry ID");
var api = new FakeErp();
var validation = new JObject
{
    ["_server_messages"] = new JArray(new JObject { ["message"] = "Salary Slip already exists for <b>EMP-1</b> &amp; EMP-2" }.ToString()).ToString(),
    ["exc"] = "private traceback"
};
var rejection = new ErpNextMethodException(417, validation.ToString()).WorkflowMessage();
Check(rejection.Contains("Salary Slip already exists for EMP-1 & EMP-2") && !rejection.Contains("traceback"),
    "Workflow validation shows ERPNext feedback without markup or traceback");
Check(!new ErpNextMethodException(400, "private traceback").WorkflowMessage().Contains("traceback"),
    "Malformed workflow responses do not expose raw errors");
var pending = (JObject)api.Document.DeepClone();
pending["start_date"] = "2026-12-01";
pending["end_date"] = "2026-12-31";
var duplicates = await PayrollSlipConflict.FindAsync(url =>
{
    var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("https://example.test" + url).Query);
    Check(query["filters"] == """[["employee","in",["EMP-1"]],["start_date","=","2026-12-01"],["end_date","=","2026-12-31"],["docstatus","!=",2]]""",
        "Check all non-cancelled slips for the employees and exact pay period");
    return Task.FromResult(query["limit_start"] == "0"
        ? """{"data":[{"employee":"EMP-1","name":"SS/001","docstatus":0}]}""" : """{"data":[]}""");
}, pending);
Check(duplicates.Single() == new PayrollSlipConflict("EMP-1", "SS/001", "Draft"), "Standalone draft slips are visible before approval");
pending["docstatus"] = 1;
Check((await PayrollSlipConflict.FindAsync(_ => throw new Exception("Unexpected lookup"), pending)).Count == 0,
    "Submitted payroll does not flag its generated slips");
var draft = (JObject)api.Document.DeepClone();
var populated = (JObject)draft.DeepClone();
populated["number_of_employees"] = 7;
populated["employees"] = new JArray(Enumerable.Range(1, 7).Select(i =>
    new JObject { ["employee"] = $"EMP-{i}", ["name"] = $"temporary-{i}", ["is_salary_withheld"] = i == 2 ? 1 : 0 }));
var loader = new PayrollEmployeeLoader((url, payload) =>
{
    var request = JObject.FromObject(payload);
    Check(url == "/api/method/run_doc_method" && request.Value<string>("method") == "fill_employee_details"
        && JToken.DeepEquals(JObject.Parse(request.Value<string>("docs")!), draft), "Employee selection delegates the saved payroll to ERPNext");
    return Task.FromResult(new JObject { ["docs"] = new JArray(populated), ["message"] = new JArray() }.ToString());
});
var loaded = await loader.LoadAsync("PR-1", draft);
Check(loaded.Count == 7 && loaded[1].Value<int>("is_salary_withheld") == 1 && loaded[1]["name"] == null,
    "Preserve ERPNext employee rows and withholding without temporary child names");
populated["number_of_employees"] = 11;
try { await loader.LoadAsync("PR-1", draft); throw new Exception("Accepted inconsistent row count"); }
catch (InvalidOperationException) { Check(true, "Incomplete employee list cannot overwrite payroll"); }
draft["docstatus"] = 1;
try { await loader.LoadAsync("PR-1", draft); throw new Exception("Reloaded approved payroll"); }
catch (InvalidOperationException) { Check(true, "Submitted payroll cannot reload employees"); }
var payroll = JObject.Parse("""{"status":"Submitted","docstatus":1,"salary_slips_submitted":0,"employees":[]}""");
var rows = new JArray();
Task<string> ReadSlips(string url)
{
    var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("https://example.test" + url).Query);
    if (query["filters"] != """[["payroll_entry","=","PR-1"],["docstatus","!=",2]]""")
        throw new Exception("Incorrect active salary slip filters");
    return Task.FromResult(new JObject { ["data"] = query["limit_start"] == "0" ? rows : new JArray() }.ToString());
}
var state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(!state.CanSubmit && !state.Submitted && state.Blocker?.Contains("no employees") == true, "Approved empty payroll cannot process slips or payout");
payroll["employees"] = api.Document["employees"]!.DeepClone();
state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(!state.CanSubmit && state.Blocker != null, "Employees without slips cannot submit");
rows.Add(new JObject { ["name"] = "SS-1", ["employee"] = "EMP-1", ["docstatus"] = 0 });
state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(state.CanSubmit && !state.Submitted, "Submitted payroll with draft slips still needs salary slip submission");
rows[0]["docstatus"] = 1;
rows[0]["gross_pay"] = rows[0]["net_pay"] = rows[0]["total_deduction"] = rows[0]["payment_days"] = 0;
state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(state.Submitted && !state.CanSubmit && state.Blocker?.Contains("Payment days are zero") == true
    && !state.Blocker.Contains("Payment Account"), "Zero pay with no journal confirms submission and explains zero payment days");
rows[0]["gross_pay"] = rows[0]["net_pay"] = 500;
state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(state.Submitted && state.Blocker?.Contains("no payroll Journal Entry") == true, "Nonzero pay without a journal requires accounting review");
rows[0]["journal_entry"] = "JV-1";
state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(!state.CanSubmit && state.Journal == "JV-1" && state.Blocker?.Contains("Payment Account") == true, "Submitted slips require a payment account for payout");
payroll["payment_account"] = "Bank";
state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(state.Submitted && !state.CanSubmit && state.Blocker == null, "Submitted slips with an account allow bank entry without resubmission");
rows.Add(new JObject { ["name"] = "SS-2", ["employee"] = "EMP-2", ["docstatus"] = 0 });
state = await PayrollSlipState.ReadAsync(ReadSlips, "PR-1", payroll);
Check(!state.CanSubmit && !state.Submitted && state.Blocker != null, "Partially submitted slips require review");
var edit = await api.Service.ExecuteAsync("PR-1", "edit", "Branch A", "Company A", "branch");
Check(edit.Success && api.Document["branch"]?.ToString() == "Branch A", "Bulk edit updates an allowed draft field and confirms it");
Check(!(await api.Service.ExecuteAsync("PR-1", "edit", "Company B", "Company A", "company")).Success && api.Posts.Count == 1, "Bulk edit cannot change company or arbitrary fields");
api.Document["docstatus"] = 1;
Check(!(await api.Service.ExecuteAsync("PR-1", "edit", "Branch B", "Company A", "branch")).Success && api.Posts.Count == 1, "Submitted payroll cannot be bulk edited");
api = new FakeErp();
var result = await api.Service.ExecuteAsync("PR-1", "submit", null, "Company A");
Check(result.Success && api.Document["docstatus"]!.Value<int>() == 1 && api.Posts.Count == 1, "Draft submit delegates to ERPNext and confirms state");
result = await api.Service.ExecuteAsync("PR-1", "submit", null, "Company A");
Check(!result.Success && api.Posts.Count == 1, "Already submitted entry is not submitted again");
result = await api.Service.ExecuteAsync("PR-1", "cancel", null, "Company A");
Check(result.Success && api.Document["docstatus"]!.Value<int>() == 2, "Submitted entry cancellation delegated to ERPNext");

api = new FakeErp();
result = await api.Service.ExecuteAsync("PR-1", "cancel", null, "Company A");
Check(!result.Success && api.Posts.Count == 0, "Draft cannot be cancelled");
result = await api.Service.ExecuteAsync("PR-1", "submit", null, "Company B");
Check(!result.Success && api.Posts.Count == 0, "Cross-company entry rejected before any write");
api.Document.Remove("docstatus");
result = await api.Service.ExecuteAsync("PR-1", "submit", null, null);
Check(!result.Success && api.Posts.Count == 0, "Missing authoritative status fails closed");

api = new FakeErp(); api.Slips[0]!["docstatus"] = 0;
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(!result.Success && api.Posts.Count == 0, "Draft Salary Slips block payout preparation");
api.Slips = new JArray();
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(!result.Success && api.Posts.Count == 0, "Missing Salary Slips block payout preparation");

api = new FakeErp(); api.Slips[0]!["net_pay"] = 0;
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(!result.Success && api.Posts.Count == 0, "Zero net pay cannot initiate a bank entry");
api = new FakeErp(); api.Document["payment_account"] = "";
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(!result.Success && api.Posts.Count == 0, "Missing Payment Account blocks payout");
api = new FakeErp(); api.Document["employees"]!.Last!["employee"] = "EMP-MISSING";
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(!result.Success && api.Posts.Count == 0, "Every payroll employee must have a submitted Salary Slip");

api = new FakeErp();
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(result.Success && result.JournalEntry == "JV-1" && api.Posts.Count == 1, "Salary payout creates one reviewable draft bank entry");
Check(api.BankEntries[0]!["docstatus"]!.Value<int>() == 0 && api.Posts.All(url => !url.EndsWith("submit")), "Payout preparation never submits its bank entry");
Check(api.Posts.Single().Contains("/api/v2/document/Payroll%20Entry/PR-1/method/make_bank_entry"), "Payout uses the API v2 document method instead of legacy run_doc_method");
Check(api.Gets.Any(url => Uri.UnescapeDataString(url).Contains("reference_name")) && api.Gets.Any(url => Uri.UnescapeDataString(url).Contains("Bank Entry")), "Duplicate check uses linked bank/cash entries, not accrual journals");
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(result.Success && api.Posts.Count == 1, "Existing payout reused without a duplicate POST");

api = new FakeErp(); api.FailPost = true;
result = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(!result.Success && api.Posts.Count == 1, "Failed payout POST is not automatically retried");
api = new FakeErp();
result = await api.Service.ExecuteAsync("PR-1", "delete", null, "Company A");
Check(!result.Success && api.Deletes == 0, "Linked Salary Slips prevent draft deletion");
api.Slips = new JArray();
result = await api.Service.ExecuteAsync("PR-1", "delete", null, "Company A");
Check(result.Success && api.Deletes == 1, "Unlinked draft deletion uses ERPNext delete");

api = new FakeErp();
result = await api.Service.ExecuteAsync("PR-1", "assign", "reviewer@example.test", "Company A");
Check(result.Success && api.Posts.Single().EndsWith("assign_to.add"), "Assignment uses ERPNext assignment endpoint");
api = new FakeErp(); api.UserEnabled = false;
result = await api.Service.ExecuteAsync("PR-1", "assign", "disabled@example.test", "Company A");
Check(!result.Success && api.Posts.Count == 0, "Disabled assignees rejected before assignment");
api = new FakeErp(); api.Document["_assign"] = "[\"a@example.test\",\"b@example.test\"]";
result = await api.Service.ExecuteAsync("PR-1", "clear-assignment", null, "Company A");
Check(result.Success && api.Posts.Count == 2 && api.Posts.All(url => url.EndsWith("assign_to.remove")), "All listed assignments are removed");
api = new FakeErp();
Check((await api.Service.ExecuteAsync("PR-1", "assignment-rule", null, "Company A")).Success && api.Posts.Single().EndsWith("bulk_apply"), "Assignment rule evaluation uses ERPNext bulk_apply");
api = new FakeErp();
Check((await api.Service.ExecuteAsync("PR-1", "tags", "Payroll, December", "Company A")).Success && api.Posts.Single().EndsWith("add_tags"), "Tags use ERPNext tag endpoint");

api = new FakeErp();
var started = new TaskCompletionSource(); var release = new TaskCompletionSource();
api.HoldPost = async () => { started.SetResult(); await release.Task; };
var first = api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
await started.Task;
var second = await api.Service.ExecuteAsync("PR-1", "payout", null, "Company A");
Check(!second.Success && api.Posts.Count == 1, "Concurrent processing of the same payroll is rejected");
release.SetResult(); await first;
var slipDoc = JObject.Parse("""{"doctype":"Salary Slip","name":"SS/1","company":"Company A","employee":"EMP-1","modified":"v1","docstatus":0,"payroll_entry":"PR-1","earnings":[{"name":"ROW-1","salary_component":"Basic","amount":100}]}""");
var slipWrites = new List<(string Url, JObject Data)>();
var rights = """{"message":{"permissions":{"read":1,"write":1,"delete":1,"cancel":1,"submit":1,"create":1,"amend":1,"print":1}}}""";
Task<string> WriteSlip(string url, object data)
{
    slipWrites.Add((url,JObject.FromObject(data)));
    return Task.FromResult("""{"message":{"name":"SS/1-1","amended_from":"SS/1","docstatus":0}}""");
}
var slipService = new SalarySlipActions(url => Task.FromResult(url.Contains("get_doc_permissions") ? rights :
    url.EndsWith("SS%2F1") ? new JObject { ["data"] = slipDoc }.ToString() : throw new Exception("Bad slip path")),
    WriteSlip, WriteSlip, url => WriteSlip(url,new {}));
var full = new Erp_Aits.Models.PayrollEntryAccess(true,true,true,"Company A");
var slipForm = new FormCollection(new Dictionary<string,Microsoft.Extensions.Primitives.StringValues> {
    ["posting_date"]="2026-12-16", ["earnings"]="123.45", ["employee"]="OTHER", ["net_pay"]="999"
});
Check((await slipService.AllowedAsync(slipDoc,full)).SetEquals(["save","submit","delete","print"]), "Draft slip action permissions");
await slipService.ExecuteAsync("SS/1","save","v1",full,slipForm);
var savedPatch=slipWrites.Single().Data;
Check(savedPatch["earnings"]![0]!["amount"]!.Value<decimal>()==123.45m && savedPatch["earnings"]![0]!["name"]!.ToString()=="ROW-1"
    && savedPatch["net_pay"]==null && savedPatch["employee"]==null, "Draft updates preserve component IDs and exclude employee and calculated fields");
foreach(var attempt in new[]{("submit","old",full),("cancel","v1",full),("delete","v1",full with {CanDelete=false}),("save","v1",full with {Company="Other"})})
{
    try { await slipService.ExecuteAsync("SS/1",attempt.Item1,attempt.Item2,attempt.Item3,slipForm); throw new Exception("Unexpected slip write"); }
    catch(InvalidOperationException) { Check(slipWrites.Count==1, "Disallowed or stale slip action prevented before write"); }
}
await slipService.ExecuteAsync("SS/1","submit","v1",full,slipForm);
Check(slipWrites.Last().Url.EndsWith("frappe.client.submit"), "Submit uses ERPNext document submission");
slipDoc["docstatus"]=1;
Check((await slipService.AllowedAsync(slipDoc,full)).SetEquals(["cancel","print"]), "Submitted slip is read-only");
await slipService.ExecuteAsync("SS/1","cancel","v1",full,slipForm);
Check(slipWrites.Last().Url.EndsWith("frappe.client.cancel"), "Cancel uses ERPNext document cancellation");
slipDoc["docstatus"]=2;
var amended=await slipService.ExecuteAsync("SS/1","amend","v1",full,slipForm);
Check(amended=="SS/1-1" && slipWrites.Last().Data["doc"]!["earnings"]![0]!["name"]==null, "Amend creates a linked draft without original child IDs");
await slipService.ExecuteAsync("SS/1","delete","v1",full,slipForm);
Check(slipWrites.Last().Url.EndsWith("SS%2F1"),"Deletion targets only the selected document");
rights="""{"message":{"permissions":{"read":1}}}""";
Check((await slipService.AllowedAsync(slipDoc,full)).Count==0,"ERPNext read-only permissions suppress actions");
Console.WriteLine($"{passed} checks passed. All ERPNext responses are mocked; no live payroll actions executed.");

sealed class FakeErp
{
    public JObject Document = JObject.Parse("""{"name":"PR-1","doctype":"Payroll Entry","docstatus":0,"company":"Company A","payment_account":"Bank","payroll_payable_account":"Payable","employees":[{"employee":"EMP-1"}]}""");
    public JArray Slips = JArray.Parse("""[{"name":"SS-1","employee":"EMP-1","docstatus":1,"net_pay":500,"journal_entry":"ACCRUAL-1"}]""");
    public JArray BankEntries = new();
    public List<string> Posts = new(), Gets = new();
    public bool FailPost, UserEnabled = true;
    public int Deletes;
    public Func<Task>? HoldPost;
    public PayrollEntryActionsService Service { get; }
    public FakeErp() => Service = new(Get, Post, Delete);
    private Task<string> Get(string url)
    {
        Gets.Add(url);
        object data = url.StartsWith("/api/resource/Payroll%20Entry/") ? Document.DeepClone()
            : url.StartsWith("/api/resource/Salary%20Slip?") ? Slips.DeepClone()
            : url.StartsWith("/api/resource/Journal%20Entry?") ? BankEntries.DeepClone()
            : url.StartsWith("/api/resource/User/") ? new JObject { ["name"] = Uri.UnescapeDataString(url[(url.LastIndexOf('/') + 1)..]), ["enabled"] = UserEnabled ? 1 : 0 }
            : throw new Exception("Unexpected GET: " + url);
        return Task.FromResult(new JObject { ["data"] = JToken.FromObject(data) }.ToString());
    }
    private async Task<string> Post(string url, object payload)
    {
        Posts.Add(url);
        if (HoldPost != null) await HoldPost();
        if (FailPost) throw new Exception("Disconnected after POST");
        if (url.EndsWith("frappe.client.set_value"))
        {
            var edit = JObject.FromObject(payload);
            Document[edit["fieldname"]!.ToString()] = edit["value"]!.DeepClone();
        }
        if (url.EndsWith("frappe.client.submit")) Document["docstatus"] = 1;
        if (url.EndsWith("frappe.client.cancel")) Document["docstatus"] = 2;
        if (url.Contains("/method/make_bank_entry")) BankEntries.Add(new JObject { ["name"] = "JV-1", ["docstatus"] = 0 });
        return "{\"message\":null}";
    }
    private Task<string> Delete(string url) { Deletes++; return Task.FromResult("{}"); }
}
sealed class SessionFeature : ISessionFeature { public ISession Session { get; set; } = new MemorySession(); }
sealed class MemorySession : ISession
{
    private readonly Dictionary<string, byte[]> _values = new();
    public bool IsAvailable => true; public string Id => "payroll-test"; public IEnumerable<string> Keys => _values.Keys;
    public void Clear() => _values.Clear(); public void Remove(string key) => _values.Remove(key);
    public void Set(string key, byte[] value) => _values[key] = value;
    public bool TryGetValue(string key, out byte[] value) => _values.TryGetValue(key, out value!);
    public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
