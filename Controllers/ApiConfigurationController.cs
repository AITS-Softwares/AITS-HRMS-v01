using System.Net.Http.Headers;
using Erp_Aits.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers
{
    public class ApiConfigurationController : Controller
    {
        private const int ConfigurationId = 1;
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
            var configuration = await GetConfigurationAsync();
            return View(configuration ?? new ErpNextApiConfigurationViewModel());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(ErpNextApiConfigurationViewModel model)
        {
            var current = await GetConfigurationAsync();
            model.ConnectionName = string.IsNullOrWhiteSpace(model.ConnectionName) ? "Primary ERPNext" : model.ConnectionName.Trim();
            model.SiteUrl = NormalizeSiteUrl(model.SiteUrl);

            if (string.IsNullOrWhiteSpace(model.SiteUrl))
                ModelState.AddModelError(nameof(model.SiteUrl), "Enter a valid ERPNext site URL.");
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

            var apiKey = string.IsNullOrWhiteSpace(model.ApiKey) ? await GetProtectedValueAsync("ApiKeyProtected") : model.ApiKey.Trim();
            var apiSecret = string.IsNullOrWhiteSpace(model.ApiSecret) ? await GetProtectedValueAsync("ApiSecretProtected") : model.ApiSecret.Trim();
            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
            {
                ModelState.AddModelError(string.Empty, "Save both an API key and secret before testing the connection.");
                return View("Index", model);
            }

            await EnsureTableAsync();
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(@"
MERGE dbo.ErpNextApiConfigurations AS target
USING (SELECT @Id AS Id) AS source ON target.Id = source.Id
WHEN MATCHED THEN UPDATE SET ConnectionName = @ConnectionName, SiteUrl = @SiteUrl,
    ApiKeyProtected = @ApiKeyProtected, ApiSecretProtected = @ApiSecretProtected,
    IsVerified = 0, LastUpdatedAt = SYSUTCDATETIME()
WHEN NOT MATCHED THEN INSERT (Id, ConnectionName, SiteUrl, ApiKeyProtected, ApiSecretProtected, IsVerified, LastUpdatedAt)
    VALUES (@Id, @ConnectionName, @SiteUrl, @ApiKeyProtected, @ApiSecretProtected, 0, SYSUTCDATETIME());", connection);
            command.Parameters.AddWithValue("@Id", ConfigurationId);
            command.Parameters.AddWithValue("@ConnectionName", model.ConnectionName);
            command.Parameters.AddWithValue("@SiteUrl", model.SiteUrl);
            command.Parameters.AddWithValue("@ApiKeyProtected", _protector.Protect(apiKey));
            command.Parameters.AddWithValue("@ApiSecretProtected", _protector.Protect(apiSecret));
            await command.ExecuteNonQueryAsync();

            TempData["Success"] = "ERPNext connection details saved securely.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TestSavedConnection()
        {
            var configuration = await GetConfigurationAsync();
            if (configuration is null)
            {
                TempData["Error"] = "Save the ERPNext connection details before testing.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                var apiKey = await GetProtectedValueAsync("ApiKeyProtected");
                var apiSecret = await GetProtectedValueAsync("ApiSecretProtected");
                if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
                    throw new InvalidOperationException("Saved API credentials are unavailable. Save the connection again.");

                using var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(30);
                using var request = new HttpRequestMessage(HttpMethod.Get, configuration.SiteUrl.TrimEnd('/') + "/api/method/frappe.auth.get_logged_user");
                request.Headers.Authorization = new AuthenticationHeaderValue("token", $"{apiKey}:{apiSecret}");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using var response = await client.SendAsync(request);
                var responseBody = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"ERPNext returned {(int)response.StatusCode} ({response.ReasonPhrase}).");

                var signedInAs = JObject.Parse(responseBody)["message"]?.ToString();
                var tester = string.IsNullOrWhiteSpace(signedInAs) ? "the configured ERPNext user" : signedInAs;
                await UpdateTestResultAsync(true, tester);
                TempData["Success"] = $"ERPNext connection verified. Signed in as {tester}.";
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ERPNext connection test failed.");
                await UpdateTestResultAsync(false, null);
                TempData["Error"] = "ERPNext connection could not be verified. " + ex.Message;
            }

            return RedirectToAction(nameof(Index));
        }

        private async Task EnsureTableAsync()
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(@"
IF OBJECT_ID(N'dbo.ErpNextApiConfigurations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ErpNextApiConfigurations (
        Id INT NOT NULL PRIMARY KEY,
        ConnectionName NVARCHAR(150) NOT NULL,
        SiteUrl NVARCHAR(2048) NOT NULL,
        ApiKeyProtected NVARCHAR(MAX) NOT NULL,
        ApiSecretProtected NVARCHAR(MAX) NOT NULL,
        IsVerified BIT NOT NULL CONSTRAINT DF_ErpNextApiConfigurations_IsVerified DEFAULT (0),
        LastTestedAt DATETIME2 NULL,
        LastTestedUser NVARCHAR(256) NULL,
        LastUpdatedAt DATETIME2 NOT NULL
    );
END", connection);
            await command.ExecuteNonQueryAsync();
        }

        private async Task<ErpNextApiConfigurationViewModel?> GetConfigurationAsync()
        {
            await EnsureTableAsync();
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(@"SELECT ConnectionName, SiteUrl, ApiKeyProtected, ApiSecretProtected, IsVerified, LastTestedAt, LastTestedUser FROM dbo.ErpNextApiConfigurations WHERE Id = @Id", connection);
            command.Parameters.AddWithValue("@Id", ConfigurationId);
            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync()) return null;
            return new ErpNextApiConfigurationViewModel
            {
                ConnectionName = reader.GetString(0),
                SiteUrl = reader.GetString(1),
                HasSavedApiKey = !reader.IsDBNull(2),
                HasSavedApiSecret = !reader.IsDBNull(3),
                IsVerified = reader.GetBoolean(4),
                LastTestedAt = reader.IsDBNull(5) ? null : reader.GetDateTime(5),
                LastTestedUser = reader.IsDBNull(6) ? null : reader.GetString(6)
            };
        }

        private async Task<string?> GetProtectedValueAsync(string columnName)
        {
            await EnsureTableAsync();
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand($"SELECT {columnName} FROM dbo.ErpNextApiConfigurations WHERE Id = @Id", connection);
            command.Parameters.AddWithValue("@Id", ConfigurationId);
            var protectedValue = await command.ExecuteScalarAsync() as string;
            return string.IsNullOrWhiteSpace(protectedValue) ? null : _protector.Unprotect(protectedValue);
        }

        private async Task UpdateTestResultAsync(bool verified, string? user)
        {
            await EnsureTableAsync();
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(@"UPDATE dbo.ErpNextApiConfigurations SET IsVerified = @Verified, LastTestedAt = SYSUTCDATETIME(), LastTestedUser = @User WHERE Id = @Id", connection);
            command.Parameters.AddWithValue("@Verified", verified);
            command.Parameters.AddWithValue("@User", (object?)user ?? DBNull.Value);
            command.Parameters.AddWithValue("@Id", ConfigurationId);
            await command.ExecuteNonQueryAsync();
        }

        private static string NormalizeSiteUrl(string? siteUrl)
        {
            if (!Uri.TryCreate(siteUrl?.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                return string.Empty;
            return uri.GetLeftPart(UriPartial.Authority) + uri.AbsolutePath.TrimEnd('/');
        }
    }
}
