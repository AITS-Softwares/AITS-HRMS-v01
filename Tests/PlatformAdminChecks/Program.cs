using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;

var passed=0;
void Check(bool condition,string label){if(!condition)throw new Exception(label);Console.WriteLine("PASS: "+label);passed++;}

foreach (var value in new[] { "", "Revision 1", "Quotes: \"value\"\nUnicode: é" })
{
    using var audit = System.Text.Json.JsonDocument.Parse(PlatformAuditValue.Serialize(value));
    Check(audit.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object &&
        audit.RootElement.GetProperty("value").GetString() == value,
        "Audit values use a JSON object and preserve their text for SQL ISJSON constraints");
}

Check(PlatformAdminStore.Scheme=="HRMS.PlatformAdmin","Super-admin authentication uses the HRMS-only scheme");
Check(PlatformAdminStore.Role=="HRMS.PlatformSuperAdmin","Super-admin authorization uses the HRMS-only role");

var provider=new EphemeralDataProtectionProvider();
var protectedPassword=PlatformEmailSettings.Protector(provider).Protect("smtp-secret-value");
Check(!protectedPassword.Contains("smtp-secret-value",StringComparison.Ordinal),"SMTP password is protected at rest");
Check(PlatformEmailSettings.Protector(provider).Unprotect(protectedPassword)=="smtp-secret-value","HRMS SMTP protector can recover its value");
try { provider.CreateProtector("CRM.PlatformSmtpCredentials.v1").Unprotect(protectedPassword); throw new Exception("Cross-product protector accepted HRMS value"); }
catch(CryptographicException){Check(true,"CRM protection purpose cannot decrypt HRMS SMTP values");}
Check(!new SmtpSettings("sender@example.test","plain-secret","smtp.example.test",587,true).ToString()!.Contains("plain-secret",StringComparison.Ordinal),"SMTP settings do not reveal passwords through ToString");

var login=new PlatformLogin { Email="not-an-email",Password="" };
var validation=new List<ValidationResult>();
Check(!Validator.TryValidateObject(login,new ValidationContext(login),validation,true),"Super-admin login model rejects invalid credentials input");
var request=new UpgradeRequestInput { PlanName="Standard",RequestedUserLimit=0,Message="Please upgrade" };
validation=[];
Check(!Validator.TryValidateObject(request,new ValidationContext(request),validation,true),"Upgrade model rejects invalid requested user allowances");

var hasher=new PasswordHasher<string>();
var hash=hasher.HashPassword("admin@example.test","A-long-test-password");
Check(!hash.Contains("A-long-test-password",StringComparison.Ordinal),"Provisioned admin password is one-way hashed");
Check(hasher.VerifyHashedPassword("admin@example.test",hash,"A-long-test-password")!=PasswordVerificationResult.Failed,"Provisioned admin hash verifies correctly");

var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","..","..",".."));
var migration=File.ReadAllText(Path.Combine(root,"Database","Scripts","005_AddPlatformAdministration.sql"));
var store=File.ReadAllText(Path.Combine(root,"Services","PlatformAdminStore.cs"));
var upgrade=File.ReadAllText(Path.Combine(root,"Controllers","AccountController.Upgrades.cs"));
var signupSender=File.ReadAllText(Path.Combine(root,"Services","CompanySignupEmailSender.cs"));
var appSettings=File.ReadAllText(Path.Combine(root,"appsettings.json"));
Check(migration.Contains("UX_UpgradeRequests_OpenCompany",StringComparison.Ordinal),"Database enforces one open upgrade request per company");
Check(store.Contains("PlatformRevision=@Revision",StringComparison.Ordinal),"Company administration uses optimistic concurrency");
Check(store.Contains("INSERT dbo.PlatformAudit",StringComparison.Ordinal),"Administrative state changes write audit records");
Check(upgrade.IndexOf("SubmitRequest",StringComparison.Ordinal)<upgrade.IndexOf("notifier.Send",StringComparison.Ordinal),"Upgrade request is persisted before notification delivery");
Check(upgrade.Contains("SetEmailState(id,\"Failed\"",StringComparison.Ordinal),"Notification failure retains and marks the saved request");
Check(signupSender.Contains("IPlatformEmailSettings",StringComparison.Ordinal) && !signupSender.Contains("EmailSettings:Password",StringComparison.Ordinal),"Signup email uses protected platform SMTP settings");
Check(!appSettings.Contains("\"Password\": \"",StringComparison.Ordinal) || appSettings.Contains("\"Password\": \"\"",StringComparison.Ordinal),"Application configuration contains no plaintext SMTP password");

Console.WriteLine($"{passed} platform-admin and upgrade checks passed. No database or email was changed.");
