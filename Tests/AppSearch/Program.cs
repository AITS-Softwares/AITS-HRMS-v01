using System.Reflection;
using Erp_Aits.Controllers;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Extensions.FileProviders;
using Newtonsoft.Json.Linq;

var passed = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS: " + message); passed++;
}
ControllerActionDescriptor Page(string controller, string action, string method = "GET") => new()
{
    ControllerName = controller, ActionName = action,
    ActionConstraints = new List<IActionConstraintMetadata> { new HttpMethodActionConstraint(new[] { method }) }
};
var actions = new[] { Page("HR", "Employee"), Page("HR", "EmployeeDetails"), Page("HR", "CreateEmployee"),
    Page("HR", "Employee", "POST"), Page("HR", "SyncEmployeesFromErpNext"), Page("HR", "DeleteEmployee"),
    Page("HR", "EditEmployee"), Page("Account", "Login"), Page("Home", "Index"), Page("Users", "Index"),
    Page("Leads", "Index"), Page("ApiConfiguration", "Index"), Page("HR", "UnknownPage") };
var catalog = AppSearchCatalog.Build(actions, (_, action) => action != "UnknownPage");
Check(catalog.Count(p => p.Action == "Employee") == 1, "Only the GET Employee page is searchable");
Check(catalog.All(p => !new[] { "EmployeeDetails", "SyncEmployeesFromErpNext", "DeleteEmployee", "EditEmployee", "Login", "UnknownPage" }.Contains(p.Action)), "Mutations, record details, login and missing views excluded");
Check(catalog.Any(p => p.Title == "New Employee") && catalog.Any(p => p.Title == "Dashboard"), "Human-readable page and command names");

var provider = new Descriptors(actions);
var env = new EnvironmentStub { ContentRootPath = Directory.GetCurrentDirectory() };
var service = new AppSearchCatalog(provider, env, new ApplicationPartManager());
var access = DispatchProxy.Create<IPageAccessService, AccessStub>();
SearchController Search(string? userId, string? loginType = null, string? role = null)
{
    var context = new DefaultHttpContext();
    context.Features.Set<ISessionFeature>(new SessionFeature { Session = new MemorySession() });
    if (userId != null) context.Session.SetString("UserId", userId);
    if (loginType != null) context.Session.SetString("LoginType", loginType);
    if (role != null) context.Session.SetString("UserRole", role);
    return new SearchController(service, access) { ControllerContext = new ControllerContext { HttpContext = context }, Url = new Links() };
}
Check(await Search(null).Pages() is UnauthorizedResult, "Signed-out requests cannot retrieve the search catalog");
var regular = JArray.FromObject(((JsonResult)await Search("7").Pages()).Value!);
Check(regular.Any(p => p["title"]!.ToString() == "Employee"), "Existing HR navigation remains searchable");
Check(!regular.Any(p => p["title"]!.ToString() == "Users"), "Users administration hidden without permission");
Check(regular.Any(p => p["title"]!.ToString() == "Leads"), "Explicitly permitted non-HR pages searchable");
var admin = JArray.FromObject(((JsonResult)await Search("7", "Company", "Admin").Pages()).Value!);
Check(admin.Any(p => p["title"]!.ToString() == "Users"), "Company administrator can find Users");
Check(admin.All(p => p["url"]!.ToString().StartsWith('/')), "Search returns local application links");
Check(EmployeeListFilters.NormalizeStatus(null, false) == "Active", "Employee list defaults to Active only when no status was supplied");
Check(EmployeeListFilters.NormalizeStatus("", true) == "All", "Legacy blank status query means All instead of Active");
Check(EmployeeListFilters.NormalizeStatus("All", true) == "All", "Explicit All status survives query normalization");
Check(new[] { "Active", "Inactive", "Suspended", "Left" }.All(status => EmployeeListFilters.MatchesStatus(status, "All")), "All includes every employee status");
Check(EmployeeListFilters.MatchesStatus("Inactive", "Inactive") && !EmployeeListFilters.MatchesStatus("Active", "Inactive"), "Individual employee status filters remain exact");
Console.WriteLine($"{passed} checks passed. No live data queried or changed.");

public class AccessStub : DispatchProxy
{
    protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name == "GetUserPermissionsList"
        ? Task.FromResult(new List<Permission> { new() { ControllerName = "Leads", ActionName = "Index" } })
        : throw new NotSupportedException();
}
sealed class Descriptors(ControllerActionDescriptor[] actions) : IActionDescriptorCollectionProvider
{
    public ActionDescriptorCollection ActionDescriptors { get; } = new(actions.Cast<ActionDescriptor>().ToList(), 1);
}
sealed class EnvironmentStub : Microsoft.AspNetCore.Hosting.IWebHostEnvironment
{
    public string ApplicationName { get; set; } = "Erp_Aits";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = "";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = "";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
sealed class MemorySession : ISession
{
    private readonly Dictionary<string, byte[]> _values = new();
    public bool IsAvailable => true;
    public string Id => "search-test";
    public IEnumerable<string> Keys => _values.Keys;
    public void Clear() => _values.Clear();
    public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public void Remove(string key) => _values.Remove(key);
    public void Set(string key, byte[] value) => _values[key] = value;
    public bool TryGetValue(string key, out byte[] value) => _values.TryGetValue(key, out value!);
}
sealed class SessionFeature : ISessionFeature
{
    public ISession Session { get; set; } = new MemorySession();
}
sealed class Links : IUrlHelper
{
    public ActionContext ActionContext { get; } = new();
    public string? Action(UrlActionContext actionContext) => $"/{actionContext.Controller}/{actionContext.Action}";
    public string? Content(string? contentPath) => contentPath;
    public bool IsLocalUrl(string? url) => url?.StartsWith('/') == true;
    public string? Link(string? routeName, object? values) => null;
    public string? RouteUrl(UrlRouteContext routeContext) => null;
}
