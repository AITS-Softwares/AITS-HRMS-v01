using Erp_Aits.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Infrastructure.ErpNext
{
    /// <summary>
    /// Resolves the active ERPNext connection from the saved API Config record.
    /// </summary>
    public sealed class ErpNextConnectionResolver
    {
        private const int ConfigurationId = 1;
        private readonly string? _connectionString;
        private readonly IDataProtector _protector;
        private readonly ILogger<ErpNextConnectionResolver> _logger;

        public ErpNextConnectionResolver(
            IConfiguration configuration,
            IDataProtectionProvider dataProtectionProvider,
            ILogger<ErpNextConnectionResolver> logger)
        {
            _connectionString = configuration.GetConnectionString("DefaultConnection");
            _protector = dataProtectionProvider.CreateProtector("Erp_Aits.ApiConfiguration.v1");
            _logger = logger;
        }

        public ErpNextConnectionSettings Resolve()
        {
            return GetSavedConnection()
                ?? new ErpNextConnectionSettings(string.Empty, string.Empty, string.Empty);
        }

        private ErpNextConnectionSettings? GetSavedConnection()
        {
            if (string.IsNullOrWhiteSpace(_connectionString))
                return null;

            try
            {
                using var connection = new SqlConnection(_connectionString);
                connection.Open();
                using var command = new SqlCommand(@"
IF OBJECT_ID(N'dbo.ErpNextApiConfigurations', N'U') IS NULL
    SELECT CAST(NULL AS NVARCHAR(2048)) AS SiteUrl, CAST(NULL AS NVARCHAR(MAX)) AS ApiKeyProtected, CAST(NULL AS NVARCHAR(MAX)) AS ApiSecretProtected;
ELSE
    SELECT SiteUrl, ApiKeyProtected, ApiSecretProtected
    FROM dbo.ErpNextApiConfigurations WHERE Id = @Id;", connection);
                command.Parameters.AddWithValue("@Id", ConfigurationId);
                using var reader = command.ExecuteReader();
                if (!reader.Read() || reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2))
                    return null;

                var siteUrl = reader.GetString(0).Trim().TrimEnd('/');
                var apiKey = _protector.Unprotect(reader.GetString(1));
                var apiSecret = _protector.Unprotect(reader.GetString(2));
                return string.IsNullOrWhiteSpace(siteUrl) || string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret)
                    ? null
                    : new ErpNextConnectionSettings(siteUrl, apiKey, apiSecret);
            }
            catch (Exception ex)
            {
                // Do not prevent application startup if API Config has not yet been created.
                _logger.LogWarning(ex, "Unable to load the saved ERPNext API configuration.");
                return null;
            }
        }
    }

    public sealed record ErpNextConnectionSettings(string BaseUrl, string ApiKey, string ApiSecret)
    {
        public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl)
            && !string.IsNullOrWhiteSpace(ApiKey)
            && !string.IsNullOrWhiteSpace(ApiSecret);
    }
}
