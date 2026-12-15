using System.Reflection;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Erp_Aits.Infrastructure.ErpNext;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

var passed = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS: " + message);
    passed++;
}

var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();

DefaultHttpContext Context(string controller, string action, string method = "GET", string path = "/")
{
    var context = new DefaultHttpContext { RequestServices = services };
    context.Features.Set<ISessionFeature>(new SessionFeature { Session = new MemorySession() });
    context.Request.RouteValues["controller"] = controller;
    context.Request.RouteValues["action"] = action;
    context.Request.Method = method;
    context.Request.Path = path;
    context.Response.Body = new MemoryStream();
    return context;
}

CompanyContext Company(
    string loginType = "Company",
    string role = "Admin",
    int? userId = null,
    bool onLeave = false,
    CompanyAccessState state = CompanyAccessState.Legacy,
    bool mapped = true) =>
    new(7, "Company Seven", loginType, userId, "actor@example.test", role, onLeave, state,
        DateTime.UtcNow, null, null, 3, mapped ? "https://erp-seven.example.test" : null,
        mapped ? "ERP Company Seven" : null, mapped ? 5 : 0, mapped);

async Task<(DefaultHttpContext Context, bool Reached)> RunTenant(
    DefaultHttpContext context, CompanyContext? company, string[]? allowedActions = null, bool trialsEnabled = false, bool publicSignupEnabled = false)
{
    var reached = false;
    var middleware = new TenantAuthorizationMiddleware(_ =>
    {
        reached = true;
        return Task.CompletedTask;
    });
    var resolver = new ResolverStub(company);
    var access = DispatchProxy.Create<IPageAccessService, AccessStub>();
    ((AccessStub)(object)access).AllowedActions = new HashSet<string>(allowedActions ?? [], StringComparer.OrdinalIgnoreCase);
    var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["CompanyIsolation:EnableLegacyUnscopedModules"] = "false"
        ,["CompanyTrials:Enabled"] = trialsEnabled.ToString()
        ,["CompanyTrials:PublicSignupEnabled"] = publicSignupEnabled.ToString()
    }).Build();
    await middleware.InvokeAsync(context, resolver, access, configuration);
    return (context, reached);
}

var login = await RunTenant(Context("Account", "Login", path: "/Account/Login"), null);
Check(login.Reached, "Exact Account.Login GET route remains anonymous");

var register = await RunTenant(Context("Account", "Register", path: "/Account/Register"), null);
Check(!register.Reached && register.Context.Response.StatusCode == 404,
    "Legacy direct registration is blocked until OTP signup replaces it");

var enabledSignup = await RunTenant(Context("Account", "Register", path: "/Account/Register"), null,
    trialsEnabled: true, publicSignupEnabled: true);
Check(enabledSignup.Reached, "OTP signup routes open only when both trial and public-signup flags are enabled");

var anonymousHtml = Context("Home", "Index", path: "/Home/Index");
anonymousHtml.Session.SetString("CompanyId", "999");
anonymousHtml.Session.SetString("LoginType", "Company");
var missing = await RunTenant(anonymousHtml, null);
Check(!missing.Reached && missing.Context.Response.StatusCode == 302 &&
      missing.Context.Response.Headers.Location.ToString().StartsWith("/Account/Login", StringComparison.Ordinal),
    "Invalid HTML session redirects to login");
Check(!missing.Context.Session.Keys.Any(), "Invalid identity clears stale session values");

var anonymousJson = Context("HR", "CreateEmployee", "POST", "/HR/CreateEmployee");
anonymousJson.Request.Headers.Accept = "application/json";
var missingJson = await RunTenant(anonymousJson, null);
Check(!missingJson.Reached && missingJson.Context.Response.StatusCode == 401,
    "Invalid JSON/mutation request receives 401 instead of an HTML response");

var companyAdmin = await RunTenant(Context("HR", "Employee", path: "/HR/Employee"), Company());
Check(companyAdmin.Reached, "Validated company administrator reaches tenant route");

var unmappedAdmin = await RunTenant(Context("HR", "Employee", path: "/HR/Employee"), Company(mapped: false));
Check(!unmappedAdmin.Reached && unmappedAdmin.Context.Response.StatusCode == 302 &&
      unmappedAdmin.Context.Response.Headers.Location == "/ApiConfiguration?mappingRequired=1",
    "Unmapped company administrator is routed to its ERP configuration page");

var legacyCrm = await RunTenant(Context("Customers", "Index", path: "/Customers"), Company());
Check(!legacyCrm.Reached && legacyCrm.Context.Response.StatusCode == 404,
    "Unscoped legacy CRM modules are fail-closed by default");

var nonAdminConfigContext = Context("ApiConfiguration", "Index", path: "/ApiConfiguration");
nonAdminConfigContext.Request.Headers.Accept = "application/json";
var nonAdminConfig = await RunTenant(nonAdminConfigContext, Company("User", "User", 12));
Check(!nonAdminConfig.Reached && nonAdminConfig.Context.Response.StatusCode == 403,
    "Only a company administrator can manage its ERP mapping");

var regularDeniedContext = Context("HR", "Employee", path: "/HR/Employee");
regularDeniedContext.Request.Headers.Accept = "application/json";
var regularDenied = await RunTenant(regularDeniedContext, Company("User", "User", 12));
Check(!regularDenied.Reached && regularDenied.Context.Response.StatusCode == 403,
    "Regular user without page permission is denied server-side");

var regularAllowed = await RunTenant(
    Context("HR", "Employee", path: "/HR/Employee"), Company("User", "User", 12), ["Employee"]);
Check(regularAllowed.Reached, "Regular user with exact page permission is allowed");

var createAllowed = await RunTenant(
    Context("HR", "CreateEmployee", "POST", "/HR/CreateEmployee"),
    Company("User", "Manager", 13), ["Create"]);
Check(createAllowed.Reached, "Create action requires and accepts normalized Create permission");

var mutationNoFallbackContext = Context("HR", "UpdateEmployee", "POST", "/HR/UpdateEmployee");
mutationNoFallbackContext.Request.Headers.Accept = "application/json";
var mutationNoFallback = await RunTenant(
    mutationNoFallbackContext, Company("User", "User", 12), ["Index"]);
Check(!mutationNoFallback.Reached && mutationNoFallback.Context.Response.StatusCode == 403,
    "Mutation permission never falls back to Index permission");

var readFallback = await RunTenant(
    Context("HR", "GetEmployees", "GET", "/HR/GetEmployees"),
    Company("User", "User", 12), ["Index"]);
Check(readFallback.Reached, "Read helper can inherit its controller Index permission");

var suspendedContext = Context("HR", "Employee", "POST", "/HR/Employee");
suspendedContext.Request.Headers.Accept = "application/json";
var suspended = await RunTenant(suspendedContext, Company(state: CompanyAccessState.Suspended));
Check(!suspended.Reached && suspended.Context.Response.StatusCode == 403,
    "Suspended company cannot reach business endpoint");

var expiredHtml = await RunTenant(Context("Home", "Index", path: "/Dashboard"),
    Company(state: CompanyAccessState.TrialExpired), trialsEnabled: true);
Check(!expiredHtml.Reached && expiredHtml.Context.Response.StatusCode == 302 &&
      expiredHtml.Context.Response.Headers.Location.ToString().StartsWith("/Account/TrialStatus", StringComparison.Ordinal),
    "Expired trial redirects HTML business access to plan status");

var expiredStatus = await RunTenant(Context("Account", "TrialStatus", path: "/Account/TrialStatus"),
    Company(state: CompanyAccessState.TrialExpired), trialsEnabled: true);
Check(expiredStatus.Reached, "Expired company retains authenticated plan-status access");

var trialsOff = await RunTenant(Context("Home", "Index", path: "/Dashboard"),
    Company(state: CompanyAccessState.TrialExpired), trialsEnabled: false);
Check(trialsOff.Reached, "Trial feature flag can defer expiry enforcement without disabling company isolation");

var onLeaveContext = Context("HR", "Employee", "POST", "/HR/Employee");
onLeaveContext.Request.Headers.Accept = "application/json";
var onLeave = await RunTenant(onLeaveContext, Company("User", "User", 12, onLeave: true));
Check(!onLeave.Reached && onLeave.Context.Response.StatusCode == 403,
    "On-leave user is reblocked after session creation");

Check(TenantRoutePolicy.IsSuperAdmin("SuperAdmin") &&
      !TenantRoutePolicy.IsAnonymous("SuperAdmin", "Index", "GET"),
    "Super Admin routes use a separate authentication boundary");

Check(ErpNextRequestGuard.RequireRelativeApiPath("/api/resource/Employee") == "/api/resource/Employee",
    "ERPNext relative API paths are accepted");
foreach (var rejected in new[] { "https://other.example/api/resource/User", "//other.example/api/resource/User", "/files/private.pdf", "/api/../files/private.pdf" })
{
    try { ErpNextRequestGuard.RequireRelativeApiPath(rejected); throw new Exception("Unsafe ERP path accepted: " + rejected); }
    catch (InvalidOperationException) { }
}
Check(true, "Absolute, scheme-relative, non-API, and traversal ERP paths are rejected");

var tenantOne = new ErpNextConnectionSettings("https://erp.example", "key", "secret", 1, 10, "Company One", 2, 3, 4);
var tenantTwo = tenantOne with { CompanyId = 2 };
var revisedTenant = tenantOne with { ConfigurationRevision = 3 };
Check(tenantOne.TenantScope != tenantTwo.TenantScope && tenantOne.TenantScope != revisedTenant.TenantScope,
    "ERP cache and operation scopes change across companies and configuration revisions");

ErpNextRequestGuard.EnsureCompanyBoundary(
    "/api/resource/Employee/EMP-1", "{\"data\":{\"name\":\"EMP-1\",\"company\":\"Company One\"}}", "Company One");
try
{
    ErpNextRequestGuard.EnsureCompanyBoundary(
        "/api/resource/Employee/EMP-2", "{\"data\":{\"name\":\"EMP-2\",\"company\":\"Company Two\"}}", "Company One");
    throw new Exception("Cross-company ERP response accepted");
}
catch (InvalidOperationException) { }
Check(true, "ERP responses carrying another company are rejected on both client paths");

var scopedCompanyList = Uri.UnescapeDataString(ErpNextRequestGuard.ScopeCompanyListRequest(
    "/api/resource/Company?fields=[%22name%22]&limit_page_length=100", "Company One"));
Check(scopedCompanyList.Contains("filters=[[\"name\",\"=\",\"Company One\"]]"),
    "Company lists are automatically restricted to the tenant mapping");
var scopedDepartmentList = Uri.UnescapeDataString(ErpNextRequestGuard.ScopeCompanyListRequest(
    "/api/resource/Department?fields=[%22name%22,%22company%22]&limit_page_length=500", "Company One"));
Check(scopedDepartmentList.Contains("filters=[[\"company\",\"=\",\"Company One\"]]"),
    "Company-owned ERPNext lists are automatically tenant-filtered");
var scopedWildcardPerformanceList = Uri.UnescapeDataString(ErpNextRequestGuard.ScopeCompanyListRequest(
    "/api/resource/Goal?fields=[%22*%22]&limit_page_length=500", "Company One"));
Check(scopedWildcardPerformanceList.Contains("filters=[[\"company\",\"=\",\"Company One\"]]"),
    "Wildcard Performance lists are automatically tenant-filtered");
var scopedWildcardDepartmentList = Uri.UnescapeDataString(ErpNextRequestGuard.ScopeCompanyListRequest(
    "/api/resource/Department?fields=[%22*%22]&limit_page_length=5000", "Company One"));
Check(scopedWildcardDepartmentList.Contains("filters=[[\"company\",\"=\",\"Company One\"]]"),
    "Wildcard Department refreshes are automatically tenant-filtered");
var scopedWildcardExpenseClaims = Uri.UnescapeDataString(ErpNextRequestGuard.ScopeCompanyListRequest(
    "/api/resource/Expense%20Claim?fields=[%22*%22]&limit_page_length=500", "Company One"));
Check(scopedWildcardExpenseClaims.Contains("filters=[[\"company\",\"=\",\"Company One\"]]"),
    "Wildcard Expense Claim refreshes are automatically tenant-filtered");
var scopedPaymentEntries = Uri.UnescapeDataString(ErpNextRequestGuard.ScopeCompanyListRequest(
    "/api/resource/Payment%20Entry?fields=[%22name%22,%22company%22]&limit_page_length=50", "Company One"));
Check(scopedPaymentEntries.Contains("filters=[[\"company\",\"=\",\"Company One\"]]"),
    "Payment Entry lists are automatically tenant-filtered");
Check(ErpNextRequestGuard.ScopeCompanyListRequest(
        "/api/resource/Leave%20Type?fields=[%22*%22]&limit_page_length=500", "Company One")
      == "/api/resource/Leave%20Type?fields=[%22*%22]&limit_page_length=500",
    "Global wildcard master lists are not given an invalid company filter");
var alreadyScopedSalarySlips = Uri.UnescapeDataString(ErpNextRequestGuard.ScopeCompanyListRequest(
    "/api/resource/Salary%20Slip?fields=[%22name%22,%22company%22]&filters=[[\"company\",\"=\",\"Company One\"]]", "Company One"));
Check(alreadyScopedSalarySlips.Split("Company One").Length == 2,
    "Existing Salary Slip company filters are preserved without duplication");
Check(ErpNextRequestGuard.ScopeCompanyListRequest(
        "/api/resource/Employee/EMP-1?fields=[%22name%22,%22company%22]", "Company One")
      == "/api/resource/Employee/EMP-1?fields=[%22name%22,%22company%22]",
    "Individual document requests are not rewritten");

var uploadReached = false;
var uploadMiddleware = new PrivateUploadBlockMiddleware(_ =>
{
    uploadReached = true;
    return Task.CompletedTask;
});
var upload = Context("", "", "GET", "/uploads/job-applicant/private.pdf");
await uploadMiddleware.InvokeAsync(upload);
Check(!uploadReached && upload.Response.StatusCode == 404 &&
      upload.Response.Headers.CacheControl.ToString().Contains("no-store", StringComparison.OrdinalIgnoreCase),
    "Direct public upload path is blocked with private no-store response");

var asset = Context("", "", "GET", "/css/site.css");
uploadReached = false;
await uploadMiddleware.InvokeAsync(asset);
Check(uploadReached, "Ordinary static assets remain reachable");

var resolverConnection = Environment.GetEnvironmentVariable("HRMS_COMPANY_ACCESS_TEST_CONNECTION");
if (!string.IsNullOrWhiteSpace(resolverConnection))
    await RunResolverChecks(resolverConnection);

Console.WriteLine($"{passed} company-access checks passed. No live data queried or changed.");

async Task RunResolverChecks(string connectionString)
{
    var configuration = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connectionString
        })
        .Build();
    var resolver = new CompanyContextResolver(configuration, NullLogger<CompanyContextResolver>.Instance);

    DefaultHttpContext IdentityContext(string loginType, int companyId, int? userId = null)
    {
        var context = Context("Home", "Index", path: "/Home/Index");
        context.Session.SetString("LoginType", loginType);
        context.Session.SetString("CompanyId", companyId.ToString());
        context.Session.SetString("UserRole", "ForgedRole");
        if (userId.HasValue) context.Session.SetString("UserId", userId.Value.ToString());
        return context;
    }

    var companyLogin = await resolver.ResolveAsync(IdentityContext("Company", 1));
    Check(companyLogin is { CompanyId: 1, Role: "Admin", AccessState: CompanyAccessState.TrialActive },
        "Company login role and active trial are derived from database state");
    Check(companyLogin?.HasVerifiedErpMapping == true && companyLogin.ErpNextCompany == "ERP Company A",
        "Verified ERP site/company mapping is included in validated context");

    var validUser = await resolver.ResolveAsync(IdentityContext("User", 1, 101));
    Check(validUser is { CompanyId: 1, UserId: 101, Role: "User", OnLeave: false },
        "Active user membership resolves for its own company");

    var mismatched = await resolver.ResolveAsync(IdentityContext("User", 2, 101));
    Check(mismatched is null, "User session cannot substitute another company ID");

    var inactive = await resolver.ResolveAsync(IdentityContext("User", 1, 102));
    Check(inactive is null, "Inactive user session is rejected during revalidation");

    var onLeaveUser = await resolver.ResolveAsync(IdentityContext("User", 1, 103));
    Check(onLeaveUser?.OnLeave == true, "Changed on-leave state is re-read from the database");

    var suspended = await resolver.ResolveAsync(IdentityContext("Company", 3));
    Check(suspended?.AccessState == CompanyAccessState.Suspended,
        "Inactive company resolves only as suspended for middleware denial");

    await using (var connection = new SqlConnection(connectionString))
    {
        await connection.OpenAsync();
        await using var command = new SqlCommand("UPDATE dbo.Users SET CompanyId=2 WHERE Id=101;", connection);
        await command.ExecuteNonQueryAsync();
    }
    var moved = await resolver.ResolveAsync(IdentityContext("User", 1, 101));
    Check(moved is null, "Existing session is invalid after user moves to another company");
}

sealed class ResolverStub(CompanyContext? value) : ICompanyContextResolver
{
    public Task<CompanyContext?> ResolveAsync(HttpContext httpContext, CancellationToken cancellationToken = default)
    {
        if (value is not null)
            httpContext.Items[CompanyContext.HttpContextItemKey] = value;
        return Task.FromResult(value);
    }
}

public class AccessStub : DispatchProxy
{
    public HashSet<string> AllowedActions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IPageAccessService.HasAccess))
            return Task.FromResult(args is { Length: 3 } && AllowedActions.Contains(args[2]?.ToString() ?? ""));
        throw new NotSupportedException(targetMethod?.Name);
    }
}

sealed class MemorySession : ISession
{
    private readonly Dictionary<string, byte[]> _values = new();
    public bool IsAvailable => true;
    public string Id => "company-access-test";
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
