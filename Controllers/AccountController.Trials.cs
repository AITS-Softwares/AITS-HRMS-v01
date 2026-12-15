using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Net.Mail;
using System.Security.Cryptography;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Controllers;

public partial class AccountController
{
    private const string PendingSignupSession = "PendingCompanySignup";
    private IDataProtector SignupProtector => CompanySignupOtp.Protector(
        HttpContext.RequestServices.GetRequiredService<IDataProtectionProvider>());

    [HttpGet]
    public IActionResult TrialLanding() => TrialSignupEnabled() ? View() : NotFound();

    [HttpGet]
    public async Task<IActionResult> Register()
    {
        if (!TrialSignupEnabled()) return NotFound();
        return await RegisterViewAsync();
    }

    private async Task<ViewResult> RegisterViewAsync(Company? model = null)
    {
        if (Guid.TryParse(HttpContext.Session.GetString(PendingSignupSession), out _))
        {
            await using var connection = new SqlConnection(GetConnectionString());
            await connection.OpenAsync(HttpContext.RequestAborted);
            var pending = await ReadPendingSignupAsync(connection);
            if (pending?.VerifiedAtUtc is DateTime verified &&
                verified.AddMinutes(CompanySignupOtp.VerificationMinutes) > pending.DatabaseUtc)
            {
                ViewData["VerifiedSignupEmail"] = pending.Email;
                ViewData["SignupVerifiedUntilUtc"] = verified.AddMinutes(CompanySignupOtp.VerificationMinutes);
                model ??= new Company { OfficialEmail = pending.Email };
            }
        }
        ViewData["TrialDays"] = await ReadTrialDaysAsync();
        return View("Register", model ?? new Company());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SendSignupEmailOtp(SignupEmailInput input)
    {
        if (!TrialSignupEnabled()) return NotFound();
        var email = input.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!ModelState.IsValid || email.Length == 0 || email.Length > 320 || !new EmailAddressAttribute().IsValid(email))
            return Json(new SignupEmailResponse(false, "Enter a valid official email address."));

        try
        {
            await using var connection = new SqlConnection(GetConnectionString());
            await connection.OpenAsync(HttpContext.RequestAborted);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, HttpContext.RequestAborted);

            await using (var cleanup = new SqlCommand("DELETE FROM dbo.PendingCompanySignups WHERE LastSentAtUtc<DATEADD(day,-1,SYSUTCDATETIME()) OR ConsumedAtUtc IS NOT NULL", connection, transaction))
                await cleanup.ExecuteNonQueryAsync(HttpContext.RequestAborted);

            await using (var pending = new SqlCommand("SELECT DATEDIFF(second,SYSUTCDATETIME(),DATEADD(second,@ResendSeconds,LastSentAtUtc)) FROM dbo.PendingCompanySignups WITH (UPDLOCK,HOLDLOCK) WHERE Email=@Email", connection, transaction))
            {
                pending.Parameters.AddWithValue("@ResendSeconds", CompanySignupOtp.ResendSeconds);
                pending.Parameters.AddWithValue("@Email", email);
                if (await pending.ExecuteScalarAsync(HttpContext.RequestAborted) is int seconds && seconds > 0)
                    return Json(new SignupEmailResponse(false, "Please wait before requesting another code.", email, seconds));
            }

            await using (var exists = new SqlCommand("SELECT COUNT(*) FROM dbo.Companies WITH (UPDLOCK,HOLDLOCK) WHERE LOWER(LTRIM(RTRIM(OfficialEmail)))=@Email", connection, transaction))
            {
                exists.Parameters.AddWithValue("@Email", email);
                if (Convert.ToInt32(await exists.ExecuteScalarAsync(HttpContext.RequestAborted)) > 0)
                    return Json(new SignupEmailResponse(false, "This email is already registered. Sign in or use another address."));
            }

            var id = Guid.NewGuid();
            var code = CompanySignupOtp.Generate();
            await using (var previous = new SqlCommand("SELECT Id,ProtectedCodeHash FROM dbo.PendingCompanySignups WHERE Email=@Email", connection, transaction))
            {
                previous.Parameters.AddWithValue("@Email", email);
                await using var reader = await previous.ExecuteReaderAsync(HttpContext.RequestAborted);
                if (await reader.ReadAsync(HttpContext.RequestAborted))
                {
                    try
                    {
                        while (CompanySignupOtp.Matches(SignupProtector, reader.GetGuid(0), code, reader.GetString(1)))
                            code = CompanySignupOtp.Generate();
                    }
                    catch (CryptographicException) { }
                }
            }

            await using (var save = new SqlCommand("""
                DELETE FROM dbo.PendingCompanySignups WHERE Email=@Email;
                INSERT dbo.PendingCompanySignups
                    (Id,Email,ProtectedPayload,ProtectedCodeHash,ExpiresAtUtc,LastSentAtUtc,Attempts,VerifiedAtUtc,ConsumedAtUtc)
                VALUES (@Id,@Email,N'',@Hash,DATEADD(minute,@Lifetime,SYSUTCDATETIME()),SYSUTCDATETIME(),0,NULL,NULL);
                """, connection, transaction))
            {
                save.Parameters.AddWithValue("@Id", id);
                save.Parameters.AddWithValue("@Email", email);
                save.Parameters.AddWithValue("@Hash", CompanySignupOtp.ProtectHash(SignupProtector, id, code));
                save.Parameters.AddWithValue("@Lifetime", CompanySignupOtp.LifetimeMinutes);
                await save.ExecuteNonQueryAsync(HttpContext.RequestAborted);
            }

            await _signupEmailSender.SendAsync(email, code, HttpContext.RequestAborted);
            await transaction.CommitAsync(HttpContext.RequestAborted);
            HttpContext.Session.SetString(PendingSignupSession, id.ToString());
            return Json(new SignupEmailResponse(true, "Code sent. It expires in 10 minutes.", email, CompanySignupOtp.ResendSeconds));
        }
        catch (Exception ex) when (ex is SqlException or SmtpException or InvalidOperationException or FormatException)
        {
            _logger.LogError(ex, "Could not send signup verification email.");
            return Json(new SignupEmailResponse(false, "We could not send the code. Try again or contact support."));
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifySignupEmailOtp(SignupEmailCodeInput input)
    {
        if (!TrialSignupEnabled()) return NotFound();
        var email = input.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        try
        {
            await using var connection = new SqlConnection(GetConnectionString());
            await connection.OpenAsync(HttpContext.RequestAborted);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, HttpContext.RequestAborted);
            var pending = await ReadPendingSignupAsync(connection, transaction);
            if (pending is null || !string.Equals(email, pending.Email, StringComparison.OrdinalIgnoreCase) || pending.ConsumedAtUtc is not null)
                return Json(new SignupEmailResponse(false, "Request a code for this email address first."));
            if (pending.VerifiedAtUtc is DateTime alreadyVerified &&
                alreadyVerified.AddMinutes(CompanySignupOtp.VerificationMinutes) > pending.DatabaseUtc)
                return Json(new SignupEmailResponse(true, "Email verified. Complete the form to create your company.", email,
                    Verified: true, VerifiedUntilUtc: alreadyVerified.AddMinutes(CompanySignupOtp.VerificationMinutes)));
            if (pending.Attempts >= CompanySignupOtp.MaxAttempts)
                return Json(new SignupEmailResponse(false, "You have used all 5 attempts. Request a new code."));
            if (pending.ExpiresAtUtc <= pending.DatabaseUtc)
                return Json(new SignupEmailResponse(false, "This code has expired. Request a new code."));
            if (!ModelState.IsValid || !CompanySignupOtp.Matches(SignupProtector, pending.Id, input.Code, pending.ProtectedCodeHash))
            {
                await using var attempt = new SqlCommand("UPDATE dbo.PendingCompanySignups SET Attempts=Attempts+1 WHERE Id=@Id AND Attempts<@MaxAttempts", connection, transaction);
                attempt.Parameters.AddWithValue("@Id", pending.Id);
                attempt.Parameters.AddWithValue("@MaxAttempts", CompanySignupOtp.MaxAttempts);
                await attempt.ExecuteNonQueryAsync(HttpContext.RequestAborted);
                await transaction.CommitAsync(HttpContext.RequestAborted);
                var used = pending.Attempts + 1;
                return Json(new SignupEmailResponse(false, used >= CompanySignupOtp.MaxAttempts
                    ? "You have used all 5 attempts. Request a new code."
                    : $"Incorrect code. {CompanySignupOtp.MaxAttempts - used} attempts remaining."));
            }

            await using var verified = new SqlCommand("UPDATE dbo.PendingCompanySignups SET VerifiedAtUtc=SYSUTCDATETIME() OUTPUT inserted.VerifiedAtUtc WHERE Id=@Id AND ConsumedAtUtc IS NULL", connection, transaction);
            verified.Parameters.AddWithValue("@Id", pending.Id);
            var verifiedAt = (DateTime)(await verified.ExecuteScalarAsync(HttpContext.RequestAborted)
                ?? throw new InvalidOperationException("The verification request is no longer available."));
            await transaction.CommitAsync(HttpContext.RequestAborted);
            return Json(new SignupEmailResponse(true, "Email verified. Complete the form to create your company.", email,
                Verified: true, VerifiedUntilUtc: verifiedAt.AddMinutes(CompanySignupOtp.VerificationMinutes)));
        }
        catch (Exception ex) when (ex is SqlException or CryptographicException or FormatException or InvalidOperationException)
        {
            _logger.LogError(ex, "Could not verify signup email.");
            return Json(new SignupEmailResponse(false, "We could not verify the code. Request a new code."));
        }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(Company model)
    {
        if (!TrialSignupEnabled()) return NotFound();
        if (!ModelState.IsValid) return await RegisterViewAsync(model);
        model.OfficialEmail = model.OfficialEmail.Trim().ToLowerInvariant();
        try
        {
            await using var connection = new SqlConnection(GetConnectionString());
            await connection.OpenAsync(HttpContext.RequestAborted);
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, HttpContext.RequestAborted);
            var pending = await ReadPendingSignupAsync(connection, transaction);
            if (pending?.VerifiedAtUtc is not DateTime verified || pending.ConsumedAtUtc is not null ||
                verified.AddMinutes(CompanySignupOtp.VerificationMinutes) <= pending.DatabaseUtc ||
                !string.Equals(pending.Email, model.OfficialEmail, StringComparison.OrdinalIgnoreCase))
            {
                await transaction.RollbackAsync(HttpContext.RequestAborted);
                ModelState.AddModelError(nameof(Company.OfficialEmail), "Verify this official email before creating the company. Verification is valid for 30 minutes.");
                return await RegisterViewAsync(model);
            }

            await using var command = new SqlCommand("""
                IF EXISTS (SELECT 1 FROM dbo.Companies WITH (UPDLOCK,HOLDLOCK)
                           WHERE LOWER(LTRIM(RTRIM(OfficialEmail)))=@Email)
                BEGIN SELECT CAST(0 AS int); RETURN; END;
                INSERT dbo.Companies
                    (CompanyName,ContactPersonName,OfficialEmail,PhoneNumber,CompanyAddress,GSTNumber,CompanyType,PANNumber,PasswordHash)
                VALUES (@Name,@Contact,@Email,@Phone,@Address,@Gst,@Type,@Pan,@Hash);
                DECLARE @CompanyId int=CONVERT(int,SCOPE_IDENTITY());
                DECLARE @StartedAt datetime2(7)=SYSUTCDATETIME();
                INSERT dbo.CompanyTrials (CompanyId,StartedAtUtc,ExpiresAtUtc,TrialUserLimit)
                SELECT @CompanyId,@StartedAt,DATEADD(day,TrialDays,@StartedAt),TrialUserLimit
                FROM dbo.PlatformSettings WITH (UPDLOCK,HOLDLOCK) WHERE Id=1;
                IF @@ROWCOUNT<>1 THROW 51070,'Trial configuration is missing.',1;
                SELECT @CompanyId;
                """, connection, transaction);
            command.Parameters.AddWithValue("@Name", model.CompanyName.Trim());
            command.Parameters.AddWithValue("@Contact", model.ContactPersonName.Trim());
            command.Parameters.AddWithValue("@Email", model.OfficialEmail);
            command.Parameters.AddWithValue("@Phone", model.PhoneNumber.Trim());
            command.Parameters.AddWithValue("@Address", model.CompanyAddress.Trim());
            command.Parameters.AddWithValue("@Gst", string.IsNullOrWhiteSpace(model.GSTNumber) ? DBNull.Value : model.GSTNumber.Trim().ToUpperInvariant());
            command.Parameters.AddWithValue("@Type", model.CompanyType.Trim());
            command.Parameters.AddWithValue("@Pan", model.PANNumber.Trim().ToUpperInvariant());
            command.Parameters.AddWithValue("@Hash", HashPassword(model.Password));
            var companyId = Convert.ToInt32(await command.ExecuteScalarAsync(HttpContext.RequestAborted));
            if (companyId <= 0)
            {
                await transaction.RollbackAsync(HttpContext.RequestAborted);
                ModelState.AddModelError(nameof(Company.OfficialEmail), "This email is already registered.");
                return await RegisterViewAsync(model);
            }

            await using var consume = new SqlCommand("UPDATE dbo.PendingCompanySignups SET ConsumedAtUtc=SYSUTCDATETIME() WHERE Id=@Id AND ConsumedAtUtc IS NULL", connection, transaction);
            consume.Parameters.AddWithValue("@Id", pending.Id);
            if (await consume.ExecuteNonQueryAsync(HttpContext.RequestAborted) != 1)
                throw new InvalidOperationException("This email verification was already used.");
            await transaction.CommitAsync(HttpContext.RequestAborted);
            HttpContext.Session.Remove(PendingSignupSession);
            TempData["Success"] = "Company created. Your free HRMS trial has started. Sign in to continue.";
            return RedirectToAction(nameof(Login));
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            _logger.LogError(ex, "Could not create company after email verification.");
            ModelState.AddModelError(string.Empty, "We could not create your company. Please try again.");
            return await RegisterViewAsync(model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> TrialStatus()
    {
        var context = HttpContext.GetCompanyContext();
        if (context is null) return RedirectToAction(nameof(Login));
        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync(HttpContext.RequestAborted);
        await using var command = new SqlCommand("""
            SELECT COALESCE(t.TrialUserLimit,3),t.PaidUserLimit,t.PaidPlanName
            FROM dbo.Companies c LEFT JOIN dbo.CompanyTrials t ON t.CompanyId=c.Id
            WHERE c.Id=@CompanyId;
            """, connection);
        command.Parameters.AddWithValue("@CompanyId", context.CompanyId);
        await using var reader = await command.ExecuteReaderAsync(HttpContext.RequestAborted);
        if (!await reader.ReadAsync(HttpContext.RequestAborted)) return RedirectToAction(nameof(Login));
        return View(CompanyTrialAccess.From(context, reader.GetInt32(0),
            reader.IsDBNull(1) ? null : reader.GetInt32(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
    }

    private bool TrialSignupEnabled() => _configuration.GetValue<bool>("CompanyTrials:Enabled") &&
        _configuration.GetValue<bool>("CompanyTrials:PublicSignupEnabled");

    private async Task<int> ReadTrialDaysAsync()
    {
        await using var connection = new SqlConnection(GetConnectionString());
        await connection.OpenAsync(HttpContext.RequestAborted);
        await using var command = new SqlCommand("SELECT TrialDays FROM dbo.PlatformSettings WHERE Id=1", connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(HttpContext.RequestAborted) ?? 14);
    }

    private async Task<PendingSignup?> ReadPendingSignupAsync(SqlConnection connection, SqlTransaction? transaction = null)
    {
        if (!Guid.TryParse(HttpContext.Session.GetString(PendingSignupSession), out var id)) return null;
        await using var command = new SqlCommand("""
            SELECT Id,Email,ProtectedCodeHash,ExpiresAtUtc,Attempts,VerifiedAtUtc,ConsumedAtUtc,SYSUTCDATETIME()
            FROM dbo.PendingCompanySignups WITH (UPDLOCK,HOLDLOCK)
            WHERE Id=@Id AND LastSentAtUtc>=DATEADD(day,-1,SYSUTCDATETIME());
            """, connection, transaction);
        command.Parameters.AddWithValue("@Id", id);
        await using var reader = await command.ExecuteReaderAsync(HttpContext.RequestAborted);
        return await reader.ReadAsync(HttpContext.RequestAborted)
            ? new PendingSignup(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetDateTime(3),
                reader.GetInt32(4), reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                reader.IsDBNull(6) ? null : reader.GetDateTime(6), reader.GetDateTime(7))
            : null;
    }

    private sealed record PendingSignup(Guid Id, string Email, string ProtectedCodeHash,
        DateTime ExpiresAtUtc, int Attempts, DateTime? VerifiedAtUtc, DateTime? ConsumedAtUtc, DateTime DatabaseUtc);
}
