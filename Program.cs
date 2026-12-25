using Erp_Aits.Services;
using Erp_Aits.Infrastructure.ErpNext;
using Erp_Aits.Infrastructure.ErpNext.MasterData;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using System.Data;

var builder = WebApplication.CreateBuilder(args);
System.Net.ServicePointManager.Expect100Continue = false;

// Add services
builder.Services.AddControllersWithViews(options =>
{
    options.Filters.AddService<ErpConnectionsResultFilter>();
    options.Filters.Add<MappedCompanyOptionsFilter>();
});
builder.Services.AddSingleton<ErpConnectionsCatalog>();
builder.Services.AddScoped<ErpConnectionsResultFilter>();
builder.Services.AddScoped<ErpConnectionsService>();
builder.Services.AddSingleton<AppSearchCatalog>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ErpNextReadCache>();
builder.Services.AddScoped<PerformanceErpNextData>(services => new PerformanceErpNextData(
    services.GetRequiredService<ErpNextService>(), services.GetRequiredService<ErpNextReadCache>(),
    services.GetRequiredService<ErpNextConnectionResolver>()));

// Keep API Config encryption keys in the application data folder.  Without a
// stable key ring, a restart or deployment can make database-stored API
// credentials impossible to decrypt.
var dataProtectionKeyDirectory = Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtectionKeys");
Directory.CreateDirectory(dataProtectionKeyDirectory);

// Preserve credentials already encrypted by ASP.NET Core's former per-user
// default key ring.  This performs a one-time non-destructive copy; existing
// files in the application key folder are never overwritten.
var legacyDataProtectionKeyDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "ASP.NET", "DataProtection-Keys");
if (Directory.Exists(legacyDataProtectionKeyDirectory))
{
    foreach (var legacyKeyFile in Directory.EnumerateFiles(legacyDataProtectionKeyDirectory, "*.xml"))
    {
        var destination = Path.Combine(dataProtectionKeyDirectory, Path.GetFileName(legacyKeyFile));
        if (!File.Exists(destination))
            File.Copy(legacyKeyFile, destination);
    }
}

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyDirectory));

// Database connection
builder.Services.AddScoped<IDbConnection>(sp =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    return new SqlConnection(connectionString);
});

builder.Services.AddScoped<ErpNextConnectionResolver>();
builder.Services.AddSingleton<IErpNextAuditLogger, FileErpNextAuditLogger>();
builder.Services.AddHttpClient<IErpNextClient, ErpNextClient>();
builder.Services.AddScoped<IErpNextMasterDataService, ErpNextMasterDataService>();
builder.Services.AddHttpClient<Erp_Aits.Services.ErpNextService>();
// ============================================
// REGISTER PAGE ACCESS SERVICE - ADD THIS
// ============================================
builder.Services.AddScoped<IPageAccessService, PageAccessService>();
builder.Services.AddScoped<ICompanyContextResolver, CompanyContextResolver>();
builder.Services.AddPlatformAdminAuthentication();
builder.Services.AddScoped<ICompanySignupEmailSender, CompanySignupEmailSender>();
builder.Services.AddScoped<PlatformAdminStore>();
builder.Services.AddScoped<IPlatformEmailSettings, PlatformEmailSettings>();
builder.Services.AddScoped<IUpgradeRequestNotifier, UpgradeRequestNotifier>();
builder.Services.AddScoped<PayrollEntryPermissions>();
builder.Services.AddScoped<WorkflowAppAccess>();
builder.Services.AddScoped<ErpNextApprovalWorkflows>();

// Add HttpContextAccessor
builder.Services.AddHttpContextAccessor();

// Session support
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.Name = "Aits.Hrms.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// WhatsApp Service
builder.Services.AddHttpClient<WhatsAppService>()
    .ConfigureHttpClient(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(30);
        client.DefaultRequestHeaders.Add("Accept", "application/json");
    });

builder.Services.AddScoped<WhatsAppService>();

// Campaign Scheduler
builder.Services.AddScoped<Erp_Aits.Controllers.CampaignsController>();
// Campaign delivery is not needed while testing the local HRMS screens. It can
// otherwise interrupt the debugger when its optional database tables are absent.
if (builder.Configuration.GetValue<bool>("CompanyIsolation:EnableLegacyCampaignScheduler"))
{
    builder.Services.AddHostedService<CampaignSchedulerService>();
}

builder.Services.Configure<HostOptions>(options =>
{
    options.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});

var app = builder.Build();

// Import legacy appsettings SMTP values into the protected platform settings
// row once. Signup OTP delivery reads from dbo.PlatformSettings, not directly
// from appsettings.json. Existing database-configured SMTP values are retained.
try
{
    using var emailScope = app.Services.CreateScope();
    if (emailScope.ServiceProvider.GetRequiredService<IPlatformEmailSettings>() is PlatformEmailSettings legacyEmail)
        legacyEmail.ImportLegacy();
}
catch (Exception ex)
{
    app.Logger.LogWarning(ex, "Platform SMTP settings could not be imported from appsettings.json.");
}

if (args.Length > 0 && string.Equals(args[0], "--provision-super-admin", StringComparison.Ordinal))
{
    Environment.ExitCode = await PlatformAdminProvisioning.RunAsync(args, builder.Configuration);
    return;
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseMiddleware<PrivateUploadBlockMiddleware>();
app.UseStaticFiles();
app.UseRouting();
app.UseSession();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<TenantAuthorizationMiddleware>();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
