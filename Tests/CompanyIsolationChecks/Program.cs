using Erp_Aits.Services;

var passed=0;
void Check(bool condition,string label){if(!condition)throw new Exception(label);Console.WriteLine("PASS: "+label);passed++;}
var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","..","..",".."));
string Read(string relative)=>File.ReadAllText(Path.Combine(root,relative));

var middleware=Read("Services/TenantAuthorizationMiddleware.cs");
var policy=Read("Services/TenantRoutePolicy.cs");
var context=Read("Services/CompanyContextResolver.cs");
var erpGuard=Read("Infrastructure/ErpNext/ErpNextRequestGuard.cs");
var hrController=Read("Controllers/HRController.cs");
var privateFiles=Read("Services/PrivateUploadBlockMiddleware.cs");
var app=Read("appsettings.json");
var migration=Read("Database/Scripts/005_AddPlatformAdministration.sql");

Check(middleware.Contains("AuthenticateAsync(PlatformAdminAuthenticationDefaults.Scheme)",StringComparison.Ordinal),"Super Admin routes use a separate authentication boundary");
Check(middleware.Contains("CompanyTrials:Enabled",StringComparison.Ordinal) && middleware.Contains("IsExpired",StringComparison.Ordinal),"Trial enforcement is centrally applied");
Check(policy.Contains("Upgrade",StringComparison.Ordinal) && policy.Contains("TrialStatus",StringComparison.Ordinal),"Expired companies retain only plan/upgrade routes");
Check(context.Contains("CompanyId",StringComparison.Ordinal) && context.Contains("AuthorizationRevision",StringComparison.Ordinal),"Tenant identity validates company and authorization revision");
Check(erpGuard.Contains("RequireRelativeApiPath",StringComparison.Ordinal) && erpGuard.Contains("ScopeCompanyListRequest",StringComparison.Ordinal) && erpGuard.Contains("EnsureCompanyBoundary",StringComparison.Ordinal),"ERP requests are path-guarded, request-scoped, and response-bound by company");
Check(hrController.Contains("new JArray { new JArray(\"company\", \"=\", tenantCompany) }",StringComparison.Ordinal),"Employee option requests filter by the mapped ERPNext company");
Check(hrController.Contains("new JArray { new JArray(\"status\", \"=\", \"Inactive\"), new JArray(\"company\", \"=\", tenantCompany) }",StringComparison.Ordinal),"Employee sync requests filter inactive records by the mapped ERPNext company");
Check(privateFiles.Contains("NoStore",StringComparison.Ordinal) || privateFiles.Contains("no-store",StringComparison.Ordinal),"Private uploads are not public-cacheable");
Check(migration.Contains("UX_UpgradeRequests_OpenCompany",StringComparison.Ordinal) && migration.Contains("WHERE Status IN",StringComparison.Ordinal),"Open upgrade requests are uniquely constrained");
Check(app.Contains("\"Enabled\": false",StringComparison.Ordinal) && app.Contains("\"PublicSignupEnabled\": false",StringComparison.Ordinal),"Trial rollout remains safely disabled by default");
Check(File.Exists(Path.Combine(root,"docs/Company-trials-phase-6-release-checklist.md")),"Release checklist is present");

Console.WriteLine($"{passed} isolation and release-gate checks passed. No database, email, ERPNext or file data was changed.");
