using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Erp_Aits.Controllers;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Caching.Memory;
using Newtonsoft.Json.Linq;

var passed = 0;
void Check(bool condition, string label) { if (!condition) throw new Exception(label); Console.WriteLine("PASS: " + label); passed++; }
using var memory = new MemoryCache(new MemoryCacheOptions());
var cache = new ErpNextReadCache(memory);
var calls = 0;
var release = new TaskCompletionSource<string>();
var reads = Enumerable.Range(0, 8).Select(_ => cache.ReadAsync("shared", "/same", () => { calls++; return release.Task; }, TimeSpan.FromMinutes(1))).ToArray();
release.SetResult("original");
await Task.WhenAll(reads);
Check(calls == 1 && reads.All(t => t.Result == "original"), "Concurrent identical reads share one ERP request");
cache.Invalidate("shared");
Check(await cache.ReadAsync("shared", "/same", () => Task.FromResult("updated"), TimeSpan.FromMinutes(1)) == "updated", "Write invalidation replaces cached data");
Check(await cache.ReadAsync("other-site", "/same", () => Task.FromResult("isolated"), TimeSpan.FromMinutes(1)) == "isolated", "Different connection scopes never share data");
var pending = new TaskCompletionSource<string>();
var old = cache.ReadAsync("race", "/doc", () => pending.Task, TimeSpan.FromMinutes(1));
cache.Invalidate("race"); pending.SetResult("stale"); await old;
Check(await cache.ReadAsync("race", "/doc", () => Task.FromResult("fresh"), TimeSpan.FromMinutes(1)) == "fresh", "An in-flight old read cannot repopulate the current cache");
var pageCalls = 0;
var paged = new PerformanceErpNextData(url => {
    pageCalls++;
    var rows = new JArray(Enumerable.Range(url.Contains("limit_start=500") ? 500 : 0, url.Contains("limit_start=500") ? 1 : 500).Select(i => new JObject { ["name"] = "GOAL-" + i }));
    return Task.FromResult(new JObject { ["data"] = rows }.ToString());
}, cache, "pages");
Check((await paged.ListAsync("Goal")).Count == 501 && pageCalls == 2, "Lists paginate beyond the first ERP page without per-record calls");
await paged.ListAsync("Goal");
Check(pageCalls == 2, "Repeated list requests use the cache");
var badCalls = 0;
var broken = new PerformanceErpNextData(_ => { badCalls++; return Task.FromResult("{}"); }, cache, "broken");
for (var i = 0; i < 2; i++) { try { await broken.ListAsync("Goal"); throw new Exception("Malformed data accepted"); } catch (InvalidOperationException) { } }
Check(badCalls == 2, "Malformed ERP responses are errors and are not cached");

using var handler = new FakeErp();
using var http = new HttpClient(handler) { BaseAddress = new Uri("https://erp.test") };
var erp = (ErpNextService)RuntimeHelpers.GetUninitializedObject(typeof(ErpNextService));
void Field(object target, string name, object value) => target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
Field(erp, "_httpClient", http); Field(erp, "_isConfigured", true); Field(erp, "_erpNextCompany", "Company A");
var store = new PerformanceErpNextData(erp.GetAsync, cache, "controller");
// SQL services intentionally remain uninitialized: any SQL-backed call would fail this harness.
var controller = (HRController)RuntimeHelpers.GetUninitializedObject(typeof(HRController));
Field(controller, "_performanceData", store); Field(controller, "_erpNextService", erp);
var context = new DefaultHttpContext();
controller.ControllerContext = new ControllerContext { HttpContext = context };
controller.TempData = new TempDataDictionary(context, new EmptyTempData());
var list = (ViewResult)await controller.Goal(null, null, null, null, null, null, null);
Check(((List<Goal>)list.Model!).Single().ErpNextId == "HR-GOAL-1", "Goals list comes directly from ERPNext with no local ID dependency");
var created = (RedirectToActionResult)await controller.CreateGoal(new Goal { GoalName = "New", Employee = "EMP-1", Progress = 20 });
Check(created.RouteValues!["id"]?.ToString() == "CREATED-ERP-ID", "Create redirects to the ERP document ID without writing SQL");
var goal = (ViewResult)await controller.GoalDetails("HR-GOAL-1");
Check(((Goal)goal.Model!).Progress == 25, "Goal detail loads the ERP document");
var feedback = (ViewResult)await controller.EmployeePerformanceFeedback(null, null, null, null, null);
Check(((List<EmployeePerformanceFeedback>)feedback.Model!).Single().TotalScore == 3.75m, "Feedback list preserves the ERP score");
var appraisal = (ViewResult)await controller.AppraisalDetails("APR-1");
var mapped = (Appraisal)appraisal.Model!;
Check(mapped.FinalScore == 4.25m && mapped.Kras.Single().GoalScore == 4m, "Appraisal detail preserves ERP final score and manual goal ratings");
handler.Status = 1;
var before = handler.Mutations;
await controller.SubmitAppraisal("APR-1");
Check(handler.Mutations == before, "Submission checks fresh ERP status even when draft detail was cached");
handler.Status = 0;
await controller.SubmitAppraisal("APR-1");
Check(handler.Status == 1 && handler.LastMethod == "submit", "Appraisal submission uses the ERP submit method");
await controller.CancelAppraisal("APR-1");
Check(handler.Status == 2 && handler.LastMethod == "cancel", "Appraisal cancellation uses the ERP cancel method");
handler.Fail = true; store.Invalidate();
var failed = (ViewResult)await controller.Goal(null, null, null, null, null, null, null);
Check(failed.ViewName == "PerformanceDataError" && context.Response.StatusCode == 502, "ERP failure shows an error instead of local SQL data or empty success");
Console.WriteLine($"{passed} Performance checks passed. No live ERP or database calls/writes.");

sealed class EmptyTempData : ITempDataProvider
{
    public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
    public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
}
sealed class FakeErp : HttpMessageHandler
{
    public int Status; public int Mutations; public string? LastMethod; public bool Fail;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (Fail) return new(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("ERP unavailable") };
        var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
        var doc = new JObject { ["name"] = "HR-GOAL-1", ["goal_name"] = "ERP Goal", ["employee"] = "EMP-1", ["progress"] = 25 };
        if (path.Contains("Employee Performance Feedback")) doc = new JObject { ["name"] = "FB-1", ["employee"] = "EMP-1", ["total_score"] = 3.75m, ["docstatus"] = Status };
        if (path.Contains("Appraisal")) doc = new JObject { ["name"] = "APR-1", ["employee"] = "EMP-1", ["docstatus"] = Status, ["rate_goals_manually"] = 1, ["final_score"] = 4.25m, ["goals"] = new JArray(new JObject { ["kra"] = "Delivery", ["per_weightage"] = 100, ["score"] = 4 }) };
        JToken result = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length == 3 ? new JArray(doc) : doc;
        if (request.Method != HttpMethod.Get)
        {
            Mutations++;
            if (path.Contains("frappe.client.")) { LastMethod = path.Split('.').Last(); Status = LastMethod == "submit" ? 1 : 2; result = new JObject(); }
            else result = new JObject { ["name"] = "CREATED-ERP-ID" };
            if (request.Content != null) await request.Content.ReadAsStringAsync(token);
        }
        return new(HttpStatusCode.OK) { Content = new StringContent(new JObject { ["data"] = result }.ToString(), Encoding.UTF8, "application/json") };
    }
}
