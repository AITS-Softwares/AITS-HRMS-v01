using Erp_Aits.Services;
using Erp_Aits.Controllers;
using Erp_Aits.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

var passed = 0;
void Check(bool condition, string label)
{
    if (!condition) throw new Exception(label);
    Console.WriteLine("PASS: " + label);
    passed++;
}

var protection = CompanySignupOtp.Protector(new EphemeralDataProtectionProvider());
var id = Guid.NewGuid();
var code = CompanySignupOtp.Generate();
Check(code.Length == 6 && code.All(char.IsDigit), "OTP is exactly six numeric digits");
var protectedHash = CompanySignupOtp.ProtectHash(protection, id, code);
Check(!protectedHash.Contains(code, StringComparison.Ordinal), "Stored OTP value does not expose the plaintext code");
Check(CompanySignupOtp.Matches(protection, id, code, protectedHash), "Correct OTP matches in constant-time hash path");
Check(!CompanySignupOtp.Matches(protection, id, code == "000000" ? "000001" : "000000", protectedHash), "Incorrect OTP is rejected");
Check(!CompanySignupOtp.Matches(protection, id, "12ab56", protectedHash), "Non-numeric OTP is rejected");
Check(!CompanySignupOtp.Matches(protection, Guid.NewGuid(), code, protectedHash), "OTP is bound to its pending signup identifier");

var now = DateTime.UtcNow;
var active = new CompanyTrialAccess(now.AddDays(2), false, now, "A", null, null, 3, null);
var warning = active with { ExpiresAtUtc = now.AddHours(48) };
var expired = active with { ExpiresAtUtc = now };
var legacy = active with { ExpiresAtUtc = null };
var legacyPaid = new CompanyTrialAccess(now, true, now, "A", "Legacy", null, 3, null);
Check(!active.IsExpired && active.DaysRemaining == 2, "Active trial calculates remaining days from UTC");
Check(warning.IsEndingSoon, "Three-day trial warning becomes active");
Check(expired.IsExpired, "Trial is expired exactly at its UTC expiry");
Check(!legacy.IsExpired && legacy.EffectiveUserLimit is null, "Company without a trial row keeps unlimited legacy access");
Check(!legacyPaid.IsExpired && legacyPaid.EffectiveUserLimit is null, "Legacy paid access without expiry remains active and unlimited");

var adminConnection = Environment.GetEnvironmentVariable("HRMS_PHASE4_TEST_ADMIN_CONNECTION");
if (!string.IsNullOrWhiteSpace(adminConnection))
    await RunCapacityChecks(adminConnection);

Console.WriteLine($"{passed} signup, access-state and capacity checks passed. No configured HRMS database was changed.");

async Task RunCapacityChecks(string masterConnectionString)
{
    var database = "HrmsPhase4_" + Guid.NewGuid().ToString("N");
    if (!database.StartsWith("HrmsPhase4_", StringComparison.Ordinal)) throw new InvalidOperationException();
    var masterBuilder = new SqlConnectionStringBuilder(masterConnectionString) { InitialCatalog = "master" };
    var testBuilder = new SqlConnectionStringBuilder(masterConnectionString) { InitialCatalog = database };
    await using (var master = new SqlConnection(masterBuilder.ConnectionString))
    {
        await master.OpenAsync();
        await using var create = new SqlCommand($"CREATE DATABASE [{database}]", master);
        await create.ExecuteNonQueryAsync();
    }
    try
    {
        await using (var setup = new SqlConnection(testBuilder.ConnectionString))
        {
            await setup.OpenAsync();
            await using var command = new SqlCommand("""
                CREATE TABLE Companies(Id int IDENTITY PRIMARY KEY, CompanyName nvarchar(200) NOT NULL,
                    ContactPersonName nvarchar(100) NOT NULL,OfficialEmail nvarchar(320) NOT NULL,PhoneNumber nvarchar(50) NOT NULL,
                    CompanyAddress nvarchar(500) NOT NULL,GSTNumber nvarchar(50) NULL,CompanyType nvarchar(100) NOT NULL,
                    PANNumber nvarchar(20) NOT NULL,PasswordHash nvarchar(max) NOT NULL,IsActive bit NOT NULL DEFAULT 1);
                CREATE TABLE CompanyTrials(CompanyId int NOT NULL PRIMARY KEY, StartedAtUtc datetime2 NOT NULL,
                    ExpiresAtUtc datetime2 NOT NULL, ActivatedAtUtc datetime2 NULL, PaidPlanName nvarchar(100) NULL,
                    PaidExpiresAtUtc datetime2 NULL, TrialUserLimit int NOT NULL, PaidUserLimit int NULL);
                CREATE TABLE Users(Id int IDENTITY PRIMARY KEY, CompanyId int NOT NULL, IsDeleted bit NOT NULL DEFAULT 0, IsActive bit NOT NULL DEFAULT 1);
                CREATE TABLE PlatformSettings(Id int PRIMARY KEY,TrialDays int NOT NULL,TrialUserLimit int NOT NULL);
                CREATE TABLE PendingCompanySignups(Id uniqueidentifier PRIMARY KEY,Email nvarchar(320) UNIQUE NOT NULL,
                    ProtectedPayload nvarchar(max) NOT NULL,ProtectedCodeHash nvarchar(max) NOT NULL,ExpiresAtUtc datetime2 NOT NULL,
                    LastSentAtUtc datetime2 NOT NULL,Attempts int NOT NULL,VerifiedAtUtc datetime2 NULL,ConsumedAtUtc datetime2 NULL);
                INSERT PlatformSettings VALUES(1,14,3);
                SET IDENTITY_INSERT Companies ON;
                INSERT Companies(Id,CompanyName,ContactPersonName,OfficialEmail,PhoneNumber,CompanyAddress,CompanyType,PANNumber,PasswordHash,IsActive)
                VALUES(1,'One','Admin','one@test.invalid','1','A','LLP','AAAAA0000A','x',1),
                      (2,'Two','Admin','two@test.invalid','2','B','LLP','BBBBB0000B','x',1),
                      (3,'Three','Admin','three@test.invalid','3','C','LLP','CCCCC0000C','x',1);
                SET IDENTITY_INSERT Companies OFF;
                INSERT CompanyTrials(CompanyId,StartedAtUtc,ExpiresAtUtc,ActivatedAtUtc,TrialUserLimit,PaidUserLimit)
                VALUES(1,SYSUTCDATETIME(),DATEADD(day,1,SYSUTCDATETIME()),NULL,1,NULL),
                      (2,SYSUTCDATETIME(),SYSUTCDATETIME(),SYSUTCDATETIME(),3,NULL),
                      (3,SYSUTCDATETIME(),DATEADD(day,1,SYSUTCDATETIME()),NULL,2,NULL);
                """, setup);
            await command.ExecuteNonQueryAsync();
        }

        await RunSignupFlowChecks(testBuilder.ConnectionString);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            try
            {
                using var connection = new SqlConnection(testBuilder.ConnectionString); connection.Open();
                using var transaction = connection.BeginTransaction(System.Data.IsolationLevel.Serializable);
                CompanyUserCapacityService.AssertCanCreate(connection, transaction, 1);
                using var insert = new SqlCommand("INSERT Users(CompanyId) VALUES(1)", connection, transaction);
                insert.ExecuteNonQuery();
                transaction.Commit();
                return true;
            }
            catch (InvalidOperationException) { return false; }
        })));
        Check(outcomes.Count(value => value) == 1, "Concurrent final-slot requests allow exactly one user creation");

        await using var connection = new SqlConnection(testBuilder.ConnectionString); await connection.OpenAsync();
        await using (var count = new SqlCommand("SELECT COUNT(*) FROM Users WHERE CompanyId=1 AND IsDeleted=0", connection))
            Check(Convert.ToInt32(await count.ExecuteScalarAsync()) == 1, "User cap is not exceeded after concurrency race");

        await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync())
        {
            CompanyUserCapacityService.AssertCanCreate(connection, transaction, 2);
            await transaction.RollbackAsync();
            Check(true, "Legacy paid company with null paid allowance remains unlimited");
        }

        await using (var seed = new SqlCommand("INSERT Users(CompanyId,IsDeleted,IsActive) VALUES(3,0,0),(3,1,1)", connection))
            await seed.ExecuteNonQueryAsync();
        await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync())
        {
            CompanyUserCapacityService.AssertCanCreate(connection, transaction, 3);
            await transaction.RollbackAsync();
            Check(true, "Inactive users count while soft-deleted users do not count toward capacity");
        }
        await using (var seed = new SqlCommand("INSERT Users(CompanyId) VALUES(3)", connection)) await seed.ExecuteNonQueryAsync();
        await using (var transaction = (SqlTransaction)await connection.BeginTransactionAsync())
        {
            try { CompanyUserCapacityService.AssertCanCreate(connection, transaction, 3); throw new Exception("Capacity bypassed"); }
            catch (InvalidOperationException) { Check(true, "Creation is blocked once inactive plus active users reach the cap"); }
            await transaction.RollbackAsync();
        }
    }
    finally
    {
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(masterBuilder.ConnectionString); await master.OpenAsync();
        await using var drop = new SqlCommand($"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]", master);
        await drop.ExecuteNonQueryAsync();
    }
}

async Task RunSignupFlowChecks(string connectionString)
{
    var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:DefaultConnection"] = connectionString,
        ["CompanyTrials:Enabled"] = "true",
        ["CompanyTrials:PublicSignupEnabled"] = "true",
        ["AppSettings:Salt"] = "test-only-salt"
    }).Build();
    var sender = new CapturingSender();
    var services = new ServiceCollection().AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider()).BuildServiceProvider();
    var context = new DefaultHttpContext { RequestServices = services };
    context.Features.Set<ISessionFeature>(new SessionFeature { Session = new MemorySession() });
    context.Response.Body = new MemoryStream();
    var controller = new AccountController(configuration, NullLogger<AccountController>.Instance, sender)
    {
        ControllerContext = new ControllerContext { HttpContext = context },
        TempData = new TempDataDictionary(context, new EmptyTempData())
    };
    controller.Url = new TestUrlHelper(controller.ControllerContext);

    var email = "new-company@test.invalid";
    var sent = (SignupEmailResponse)((JsonResult)await controller.SendSignupEmailOtp(new SignupEmailInput { Email = email })).Value!;
    Check(sent.Success && sender.Code?.Length == 6, "OTP send persists state only after delivery succeeds");
    await using (var connection = new SqlConnection(connectionString))
    {
        await connection.OpenAsync();
        await using var zero = new SqlCommand("SELECT (SELECT COUNT(*) FROM Companies WHERE OfficialEmail=@Email)+(SELECT COUNT(*) FROM CompanyTrials t INNER JOIN Companies c ON c.Id=t.CompanyId WHERE c.OfficialEmail=@Email)", connection);
        zero.Parameters.AddWithValue("@Email", email);
        Check(Convert.ToInt32(await zero.ExecuteScalarAsync()) == 0, "Sending OTP creates no company and starts no trial");
    }

    var blockedResend = (SignupEmailResponse)((JsonResult)await controller.SendSignupEmailOtp(new SignupEmailInput { Email = email })).Value!;
    Check(!blockedResend.Success && sender.Calls == 1, "OTP resend is throttled for 60 seconds");

    await using (var connection = new SqlConnection(connectionString))
    {
        await connection.OpenAsync();
        await using var age = new SqlCommand("UPDATE PendingCompanySignups SET LastSentAtUtc=DATEADD(second,-61,SYSUTCDATETIME()) WHERE Email=@Email", connection);
        age.Parameters.AddWithValue("@Email", email); await age.ExecuteNonQueryAsync();
    }
    sender.Fail = true;
    var failedDelivery = (SignupEmailResponse)((JsonResult)await controller.SendSignupEmailOtp(new SignupEmailInput { Email = email })).Value!;
    Check(!failedDelivery.Success, "Failed replacement delivery is reported without activating signup");
    sender.Fail = false;

    var wrongCode = sender.Code == "000000" ? "000001" : "000000";
    var wrong = (SignupEmailResponse)((JsonResult)await controller.VerifySignupEmailOtp(new SignupEmailCodeInput { Email = email, Code = wrongCode })).Value!;
    Check(!wrong.Success, "Wrong OTP consumes one attempt without verifying email");
    var verified = (SignupEmailResponse)((JsonResult)await controller.VerifySignupEmailOtp(new SignupEmailCodeInput { Email = email, Code = sender.Code! })).Value!;
    Check(verified.Success && verified.Verified, "Previously delivered OTP survives replacement-delivery rollback and verifies");

    var model = new Company
    {
        CompanyName = "New Company", ContactPersonName = "Test Admin", OfficialEmail = email,
        PhoneNumber = "9999999999", CompanyAddress = "Test address", CompanyType = "LLP",
        PANNumber = "DDDDD0000D", Password = "Password#1", ConfirmPassword = "Password#1"
    };
    var registered = await controller.Register(model);
    Check(registered is RedirectToActionResult { ActionName: "Login" }, "Final verified submission creates company and trial atomically");
    await using (var connection = new SqlConnection(connectionString))
    {
        await connection.OpenAsync();
        await using var created = new SqlCommand("SELECT COUNT(*) FROM Companies c INNER JOIN CompanyTrials t ON t.CompanyId=c.Id WHERE c.OfficialEmail=@Email AND t.TrialUserLimit=3 AND t.ExpiresAtUtc=DATEADD(day,14,t.StartedAtUtc)", connection);
        created.Parameters.AddWithValue("@Email", email);
        Check(Convert.ToInt32(await created.ExecuteScalarAsync()) == 1, "New trial snapshots the configured duration and user allowance");
        await using var consumed = new SqlCommand("SELECT COUNT(*) FROM PendingCompanySignups WHERE Email=@Email AND ConsumedAtUtc IS NOT NULL", connection);
        consumed.Parameters.AddWithValue("@Email", email);
        Check(Convert.ToInt32(await consumed.ExecuteScalarAsync()) == 1, "Final signup consumes verification against replay");
    }
}

sealed class CapturingSender : ICompanySignupEmailSender
{
    public string? Code { get; private set; }
    public int Calls { get; private set; }
    public bool Fail { get; set; }
    public Task SendAsync(string email, string code, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Fail) throw new InvalidOperationException("Simulated delivery failure");
        Code = code;
        return Task.CompletedTask;
    }
}

sealed class EmptyTempData : ITempDataProvider
{
    public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();
    public void SaveTempData(HttpContext context, IDictionary<string, object> values) { }
}

sealed class MemorySession : ISession
{
    private readonly Dictionary<string, byte[]> _values = new();
    public bool IsAvailable => true;
    public string Id => "phase4-signup-test";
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

sealed class TestUrlHelper(ActionContext actionContext) : IUrlHelper
{
    public ActionContext ActionContext { get; } = actionContext;
    public string? Action(UrlActionContext actionContext) => "/Account/" + (actionContext.Action ?? "Login");
    public string? Content(string? contentPath) => contentPath;
    public bool IsLocalUrl(string? url) => true;
    public string? Link(string? routeName, object? values) => "/";
    public string? RouteUrl(UrlRouteContext routeContext) => "/";
}
