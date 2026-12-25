using System.Net.Http.Headers;
using Erp_Aits.Infrastructure.ErpNext;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers;

public sealed class ApiConfigurationController : Controller
{
    private readonly string _connectionString;
    private readonly IDataProtector _protector;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ApiConfigurationController> _logger;

    public ApiConfigurationController(
        IConfiguration configuration,
        IDataProtectionProvider dataProtectionProvider,
        IHttpClientFactory httpClientFactory,
        ILogger<ApiConfigurationController> logger)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Default database connection is not configured.");
        _protector = dataProtectionProvider.CreateProtector("Erp_Aits.ApiConfiguration.v1");
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var company = RequireCompanyAdmin();
        var configuration = await GetConfigurationAsync(company.CompanyId);
        return View(configuration ?? new ErpNextApiConfigurationViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(ErpNextApiConfigurationViewModel model)
    {
        var company = RequireCompanyAdmin();
        var current = await GetConfigurationAsync(company.CompanyId);
        model.ConnectionName = string.IsNullOrWhiteSpace(model.ConnectionName) ? "Primary ERPNext" : model.ConnectionName.Trim();
        model.SiteUrl = NormalizeSiteUrl(model.SiteUrl);
        model.ErpNextCompany = model.ErpNextCompany?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(model.SiteUrl))
            ModelState.AddModelError(nameof(model.SiteUrl), "Enter a valid HTTP or HTTPS ERPNext site URL.");
        if (string.IsNullOrWhiteSpace(model.ErpNextCompany))
            ModelState.AddModelError(nameof(model.ErpNextCompany), "Enter the exact ERPNext Company name for this HRMS company.");
        if (current is null && string.IsNullOrWhiteSpace(model.ApiKey))
            ModelState.AddModelError(nameof(model.ApiKey), "API key is required for the first saved connection.");
        if (current is null && string.IsNullOrWhiteSpace(model.ApiSecret))
            ModelState.AddModelError(nameof(model.ApiSecret), "API secret is required for the first saved connection.");

        if (!ModelState.IsValid)
        {
            model.HasSavedApiKey = current?.HasSavedApiKey ?? false;
            model.HasSavedApiSecret = current?.HasSavedApiSecret ?? false;
            return View("Index", model);
        }

        var apiKey = string.IsNullOrWhiteSpace(model.ApiKey)
            ? await GetProtectedValueAsync(company.CompanyId, "ApiKeyProtected") : model.ApiKey.Trim();
        var apiSecret = string.IsNullOrWhiteSpace(model.ApiSecret)
            ? await GetProtectedValueAsync(company.CompanyId, "ApiSecretProtected") : model.ApiSecret.Trim();
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
        {
            ModelState.AddModelError(string.Empty, "Save both an API key and secret before testing the connection.");
            return View("Index", model);
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(HttpContext.RequestAborted);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(HttpContext.RequestAborted);
        try
        {
            int configurationId;
            await using (var command = new SqlCommand("""
                -- Required for writes to filtered indexes and indexed computed columns.
                SET ANSI_NULLS ON;
                SET ANSI_PADDING ON;
                SET ANSI_WARNINGS ON;
                SET ARITHABORT ON;
                SET CONCAT_NULL_YIELDS_NULL ON;
                SET QUOTED_IDENTIFIER ON;
                SET NUMERIC_ROUNDABORT OFF;
                DECLARE @ConfigurationId int;
                SELECT @ConfigurationId=Id FROM dbo.ErpNextApiConfigurations WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId=@CompanyId;
                IF @ConfigurationId IS NULL
                BEGIN
                    IF COLUMNPROPERTY(OBJECT_ID(N'dbo.ErpNextApiConfigurations'), N'Id', 'IsIdentity') = 1
                    BEGIN
                        INSERT dbo.ErpNextApiConfigurations
                            (CompanyId, ConnectionName, SiteUrl, ApiKeyProtected, ApiSecretProtected, IsVerified, IsEnabled, ConfigurationRevision, LastUpdatedAt)
                        VALUES (@CompanyId, @ConnectionName, @SiteUrl, @ApiKeyProtected, @ApiSecretProtected, 0, 1, 1, SYSUTCDATETIME());
                        SET @ConfigurationId = CONVERT(int, SCOPE_IDENTITY());
                    END
                    ELSE
                    BEGIN
                        -- Legacy databases allocate IDs manually; serialize allocation.
                        SELECT @ConfigurationId = ISNULL(MAX(Id), 0) + 1
                        FROM dbo.ErpNextApiConfigurations WITH (TABLOCKX, HOLDLOCK);
                        INSERT dbo.ErpNextApiConfigurations
                            (Id, CompanyId, ConnectionName, SiteUrl, ApiKeyProtected, ApiSecretProtected, IsVerified, IsEnabled, ConfigurationRevision, LastUpdatedAt)
                        VALUES (@ConfigurationId, @CompanyId, @ConnectionName, @SiteUrl, @ApiKeyProtected, @ApiSecretProtected, 0, 1, 1, SYSUTCDATETIME());
                    END
                END
                ELSE
                    UPDATE dbo.ErpNextApiConfigurations SET ConnectionName=@ConnectionName, SiteUrl=@SiteUrl,
                        ApiKeyProtected=@ApiKeyProtected, ApiSecretProtected=@ApiSecretProtected,
                        IsVerified=0, IsEnabled=1, ConfigurationRevision=ConfigurationRevision+1,
                        LastUpdatedAt=SYSUTCDATETIME() WHERE Id=@ConfigurationId AND CompanyId=@CompanyId;
                SELECT @ConfigurationId;
                """, connection, transaction))
            {
                command.Parameters.AddWithValue("@CompanyId", company.CompanyId);
                command.Parameters.AddWithValue("@ConnectionName", model.ConnectionName);
                command.Parameters.AddWithValue("@SiteUrl", model.SiteUrl);
                command.Parameters.AddWithValue("@ApiKeyProtected", _protector.Protect(apiKey));
                command.Parameters.AddWithValue("@ApiSecretProtected", _protector.Protect(apiSecret));
                configurationId = Convert.ToInt32(await command.ExecuteScalarAsync(HttpContext.RequestAborted));
            }

            await using (var mapping = new SqlCommand("""
                MERGE dbo.CompanyErpMappings WITH (HOLDLOCK) AS target
                USING (SELECT @CompanyId CompanyId) AS source ON target.CompanyId=source.CompanyId
                WHEN MATCHED THEN UPDATE SET ConfigurationId=@ConfigurationId, SiteUrlNormalized=@SiteUrlNormalized,
                    ErpNextCompany=@ErpNextCompany, IsVerified=0, VerifiedBy=NULL, VerifiedAtUtc=NULL,
                    Revision=Revision+1, UpdatedAtUtc=SYSUTCDATETIME()
                WHEN NOT MATCHED THEN INSERT
                    (CompanyId, ConfigurationId, SiteUrlNormalized, ErpNextCompany, IsVerified)
                    VALUES (@CompanyId, @ConfigurationId, @SiteUrlNormalized, @ErpNextCompany, 0);
                """, connection, transaction))
            {
                mapping.Parameters.AddWithValue("@CompanyId", company.CompanyId);
                mapping.Parameters.AddWithValue("@ConfigurationId", configurationId);
                mapping.Parameters.AddWithValue("@SiteUrlNormalized", model.SiteUrl.ToLowerInvariant());
                mapping.Parameters.AddWithValue("@ErpNextCompany", model.ErpNextCompany);
                await mapping.ExecuteNonQueryAsync(HttpContext.RequestAborted);
            }

            await transaction.CommitAsync(HttpContext.RequestAborted);
        }
        catch (SqlException ex)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _logger.LogError(ex, "ERPNext configuration save failed for company {CompanyId}.", company.CompanyId);
            model.HasSavedApiKey = current?.HasSavedApiKey ?? false;
            model.HasSavedApiSecret = current?.HasSavedApiSecret ?? false;
            ModelState.AddModelError(string.Empty,
                ex.Number is 2601 or 2627
                    ? "This connection conflicts with an existing configuration or company mapping. Contact your administrator to review the mappings."
                    : $"The ERPNext connection could not be saved (SQL error {ex.Number}). Contact your administrator to check the server logs.");
            return View("Index", model);
        }
        catch
        {
            await transaction.RollbackAsync(HttpContext.RequestAborted);
            throw;
        }

        TempData["Success"] = "This company's ERPNext connection was saved. Test it to activate the mapping.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> TestSavedConnection()
    {
        var company = RequireCompanyAdmin();
        var configuration = await GetConfigurationAsync(company.CompanyId);
        if (configuration is null)
        {
            TempData["Error"] = "Save this company's ERPNext connection details before testing.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var apiKey = await GetProtectedValueAsync(company.CompanyId, "ApiKeyProtected");
            var apiSecret = await GetProtectedValueAsync(company.CompanyId, "ApiSecretProtected");
            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
                throw new InvalidOperationException("Saved API credentials are unavailable. Save the connection again.");

            using var client = _httpClientFactory.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("token", $"{apiKey}:{apiSecret}");
            client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var signedInAs = await GetMessageAsync(client, configuration.SiteUrl + "/api/method/frappe.auth.get_logged_user");
            var companyUrl = configuration.SiteUrl + "/api/resource/Company/" + Uri.EscapeDataString(configuration.ErpNextCompany);
            await GetMessageAsync(client, companyUrl, responseProperty: "data");

            await UpdateTestResultAsync(company.CompanyId, true, signedInAs, company.ActorEmail);
            TempData["Success"] = $"ERPNext mapping verified for {configuration.ErpNextCompany}. Signed in as {signedInAs}.";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ERPNext connection test failed for company {CompanyId}.", company.CompanyId);
            await UpdateTestResultAsync(company.CompanyId, false, null, company.ActorEmail);
            TempData["Error"] = "ERPNext connection could not be verified. " + ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }

    private CompanyContext RequireCompanyAdmin()
    {
        var company = HttpContext.GetCompanyContext();
        if (company?.IsCompanyAdmin != true)
            throw new UnauthorizedAccessException("Only a company administrator can manage ERPNext configuration.");
        return company;
    }

    private async Task<ErpNextApiConfigurationViewModel?> GetConfigurationAsync(int companyId)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(HttpContext.RequestAborted);
        await using var command = new SqlCommand("""
            SELECT c.ConnectionName, c.SiteUrl, c.ApiKeyProtected, c.ApiSecretProtected,
                   c.IsVerified, c.LastTestedAt, c.LastTestedUser, m.ErpNextCompany
            FROM dbo.ErpNextApiConfigurations c
            LEFT JOIN dbo.CompanyErpMappings m ON m.CompanyId=c.CompanyId AND m.ConfigurationId=c.Id
            WHERE c.CompanyId=@CompanyId;
            """, connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        await using var reader = await command.ExecuteReaderAsync(HttpContext.RequestAborted);
        if (!await reader.ReadAsync(HttpContext.RequestAborted)) return null;
        return new ErpNextApiConfigurationViewModel
        {
            ConnectionName = reader.GetString(0), SiteUrl = reader.GetString(1),
            HasSavedApiKey = !reader.IsDBNull(2), HasSavedApiSecret = !reader.IsDBNull(3),
            IsVerified = reader.GetBoolean(4), LastTestedAt = reader.IsDBNull(5) ? null : reader.GetDateTime(5),
            LastTestedUser = reader.IsDBNull(6) ? null : reader.GetString(6),
            ErpNextCompany = reader.IsDBNull(7) ? string.Empty : reader.GetString(7)
        };
    }

    private async Task<string?> GetProtectedValueAsync(int companyId, string columnName)
    {
        if (columnName is not ("ApiKeyProtected" or "ApiSecretProtected"))
            throw new ArgumentOutOfRangeException(nameof(columnName));
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(HttpContext.RequestAborted);
        await using var command = new SqlCommand($"SELECT {columnName} FROM dbo.ErpNextApiConfigurations WHERE CompanyId=@CompanyId", connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        var protectedValue = await command.ExecuteScalarAsync(HttpContext.RequestAborted) as string;
        return string.IsNullOrWhiteSpace(protectedValue) ? null : _protector.Unprotect(protectedValue);
    }

    private async Task UpdateTestResultAsync(int companyId, bool verified, string? user, string verifiedBy)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(HttpContext.RequestAborted);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(HttpContext.RequestAborted);
        await using var command = new SqlCommand("""
            -- CompanyErpMappings has an indexed computed column.
            SET ANSI_NULLS ON;
            SET ANSI_PADDING ON;
            SET ANSI_WARNINGS ON;
            SET ARITHABORT ON;
            SET CONCAT_NULL_YIELDS_NULL ON;
            SET QUOTED_IDENTIFIER ON;
            SET NUMERIC_ROUNDABORT OFF;
            UPDATE dbo.ErpNextApiConfigurations SET IsVerified=@Verified, LastTestedAt=SYSUTCDATETIME(),
                LastTestedUser=@User, ConfigurationRevision=ConfigurationRevision+1 WHERE CompanyId=@CompanyId;
            UPDATE dbo.CompanyErpMappings SET IsVerified=@Verified,
                VerifiedBy=CASE WHEN @Verified=1 THEN @VerifiedBy ELSE NULL END,
                VerifiedAtUtc=CASE WHEN @Verified=1 THEN SYSUTCDATETIME() ELSE NULL END,
                Revision=Revision+1, UpdatedAtUtc=SYSUTCDATETIME() WHERE CompanyId=@CompanyId;
            """, connection, transaction);
        command.Parameters.AddWithValue("@Verified", verified);
        command.Parameters.AddWithValue("@User", (object?)user ?? DBNull.Value);
        command.Parameters.AddWithValue("@VerifiedBy", verifiedBy);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        await command.ExecuteNonQueryAsync(HttpContext.RequestAborted);
        await transaction.CommitAsync(HttpContext.RequestAborted);
    }

    private static async Task<string> GetMessageAsync(HttpClient client, string url, string responseProperty = "message")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"ERPNext returned {(int)response.StatusCode} ({response.ReasonPhrase}).");
        var value = JObject.Parse(body)[responseProperty];
        if (value is null || value.Type == Newtonsoft.Json.Linq.JTokenType.Null)
            throw new InvalidOperationException("ERPNext returned an incomplete verification response.");
        return value.Type == Newtonsoft.Json.Linq.JTokenType.String ? value.ToString() : "verified";
    }

    private static string NormalizeSiteUrl(string? siteUrl)
    {
        try { return ErpNextConnectionResolver.NormalizeBaseUrl(siteUrl?.Trim() ?? string.Empty); }
        catch (InvalidOperationException) { return string.Empty; }
    }
}
