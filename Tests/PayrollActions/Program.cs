using Erp_Aits.Controllers;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json.Linq;

var passed = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAILED: " + name); Console.WriteLine("PASS: " + name); passed++; }
Check(PayrollEntryActionsService.ValidateSelection([" A ", "A", "B"]).SequenceEqual(new[] { "A", "B" }), "Duplicate selected IDs processed only once");
try { PayrollEntryActionsService.ValidateSelection([]); throw new Exception("Empty selection accepted"); } catch (InvalidOperationException) { Check(true, "Empty selection rejected"); }
Check(PayrollEntryActionsController.CsvCell("=SUM(A1)") == "\"'=SUM(A1)\"", "Export neutralizes spreadsheet formulas");
Check(PayrollEntryActionsController.CsvCell("A,\"B\"") == "\"A,\"\"B\"\"\"", "Export escapes commas and quotes");
Check(typeof(PayrollEntryActionsController).GetMethod("Execute")!.IsDefined(typeof(ValidateAntiForgeryTokenAttribute), true), "Bulk changes require antiforgery validation");

var permissions = new PayrollEntryPermissions(new ConfigurationBuilder().Build(), NullLogger<PayrollEntryPermissions>.Instance);
var context = new DefaultHttpContext(); context.Features.Set<ISessionFeature>(new SessionFeature());
Check(!(await permissions.GetAsync(context)).CanEdit, "Signed-out callers cannot edit payroll");
context.Session.SetString("UserId", "7");
Check(!(await permissions.GetAsync(context)).CanDelete, "Regular caller without company mapping cannot delete payroll");
context.Session.SetString("UserRole", "Admin");
Check((await permissions.GetAsync(context)).CanEdit, "Administrator payroll access recognized without live database reads");

var api = new FakeErp();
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
Console.WriteLine($"{passed} checks passed. All ERPNext responses are mocked; no live payroll actions executed.");

sealed class FakeErp
{
    public JObject Document = JObject.Parse("""{"name":"PR-1","doctype":"Payroll Entry","docstatus":0,"company":"Company A","payment_account":"Bank","payroll_payable_account":"Payable","employees":[{"employee":"EMP-1"}]}""");
    public JArray Slips = JArray.Parse("""[{"name":"SS-1","employee":"EMP-1","docstatus":1}]""");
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
        if (url.EndsWith("run_doc_method")) BankEntries.Add(new JObject { ["name"] = "JV-1", ["docstatus"] = 0 });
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
