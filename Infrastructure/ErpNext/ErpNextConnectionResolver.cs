using System.Globalization;
using Erp_Aits.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Infrastructure.ErpNext;

/// <summary>
/// Resolves only the ERPNext connection owned by the validated request company.
/// There is deliberately no global or ConfigurationId=1 fallback.
/// </summary>
public sealed class ErpNextConnectionResolver
{
    private readonly string? _connectionString;
    private readonly IDataProtector _protector;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<ErpNextConnectionResolver> _logger;
    private ErpNextConnectionSettings? _resolved;

    public ErpNextConnectionResolver(
        IConfiguration configuration,
        IDataProtectionProvider dataProtectionProvider,
        IHttpContextAccessor httpContextAccessor,
        ILogger<ErpNextConnectionResolver> logger)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection");
        _protector = dataProtectionProvider.CreateProtector("Erp_Aits.ApiConfiguration.v1");
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
    }

    public ErpNextConnectionSettings Resolve()
    {
        if (_resolved is not null) return _resolved;

        var company = _httpContextAccessor.HttpContext?.GetCompanyContext()
            ?? throw new InvalidOperationException("A validated company context is required before ERPNext can be accessed.");
        if (!company.HasVerifiedErpMapping)
            throw new InvalidOperationException("This company does not have a verified ERPNext mapping.");
        if (string.IsNullOrWhiteSpace(_connectionString))
            throw new InvalidOperationException("The HRMS database connection is not configured.");

        try
        {
            using var connection = new SqlConnection(_connectionString);
            connection.Open();
            using var command = new SqlCommand("""
                SELECT c.Id, c.SiteUrl, c.ApiKeyProtected, c.ApiSecretProtected,
                       c.ConfigurationRevision, m.ErpNextCompany, m.Revision
                FROM dbo.CompanyErpMappings m
                INNER JOIN dbo.ErpNextApiConfigurations c
                    ON c.Id = m.ConfigurationId AND c.CompanyId = m.CompanyId
                WHERE m.CompanyId = @CompanyId
                  AND m.IsVerified = 1 AND c.IsVerified = 1 AND c.IsEnabled = 1
                  AND LOWER(RTRIM(c.SiteUrl)) = m.SiteUrlNormalized;
                """, connection);
            command.Parameters.AddWithValue("@CompanyId", company.CompanyId);
            using var reader = command.ExecuteReader();
            if (!reader.Read())
                throw new InvalidOperationException("This company's ERPNext mapping is missing, disabled, or no longer verified.");

            var siteUrl = NormalizeBaseUrl(reader.GetString(1));
            var apiKey = _protector.Unprotect(reader.GetString(2));
            var apiSecret = _protector.Unprotect(reader.GetString(3));
            var configurationRevision = reader.GetInt64(4);
            var erpCompany = reader.GetString(5).Trim();
            var mappingRevision = reader.GetInt64(6);

            if (!string.Equals(siteUrl, NormalizeBaseUrl(company.ErpNextSiteUrl!), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(erpCompany, company.ErpNextCompany, StringComparison.Ordinal))
                throw new InvalidOperationException("The ERPNext mapping changed after this request was authorized. Reload and try again.");
            if (configurationRevision != company.ConfigurationRevision)
                throw new InvalidOperationException("The ERPNext configuration changed after this request was authorized. Reload and try again.");
            if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
                throw new InvalidOperationException("This company's ERPNext credentials are unavailable.");

            _resolved = new ErpNextConnectionSettings(
                siteUrl, apiKey, apiSecret, company.CompanyId, reader.GetInt32(0), erpCompany,
                configurationRevision, mappingRevision, company.AuthorizationRevision);
            return _resolved;
        }
        catch (Exception ex) when (ex is SqlException or System.Security.Cryptography.CryptographicException)
        {
            _logger.LogError(ex, "Unable to resolve the ERPNext connection for company {CompanyId}.", company.CompanyId);
            throw new InvalidOperationException("This company's ERPNext connection could not be loaded.", ex);
        }
    }

    public static string NormalizeBaseUrl(string value)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(uri.Host))
            throw new InvalidOperationException("The ERPNext site URL is invalid.");
        return uri.GetLeftPart(UriPartial.Authority) + uri.AbsolutePath.TrimEnd('/');
    }
}

public sealed record ErpNextConnectionSettings(
    string BaseUrl,
    string ApiKey,
    string ApiSecret,
    int CompanyId,
    int ConfigurationId,
    string ErpNextCompany,
    long ConfigurationRevision,
    long MappingRevision,
    long AuthorizationRevision)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl)
        && !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(ApiSecret);

    public string TenantScope => string.Join(':',
        "company", CompanyId.ToString(CultureInfo.InvariantCulture),
        "configuration", ConfigurationId.ToString(CultureInfo.InvariantCulture), ConfigurationRevision.ToString(CultureInfo.InvariantCulture),
        "mapping", MappingRevision.ToString(CultureInfo.InvariantCulture),
        "authorization", AuthorizationRevision.ToString(CultureInfo.InvariantCulture));
}
