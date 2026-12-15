using Microsoft.Data.SqlClient;

namespace Erp_Aits.Services;

public sealed class CompanyContextResolver(IConfiguration configuration, ILogger<CompanyContextResolver> logger)
    : ICompanyContextResolver
{
    private readonly string _connectionString = configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Default database connection is not configured.");

    public async Task<CompanyContext?> ResolveAsync(
        HttpContext httpContext,
        CancellationToken cancellationToken = default)
    {
        if (httpContext.Items.TryGetValue(CompanyContext.HttpContextItemKey, out var existing))
            return existing as CompanyContext;

        var loginType = httpContext.Session.GetString("LoginType")?.Trim();
        if (!int.TryParse(httpContext.Session.GetString("CompanyId"), out var companyId) || companyId <= 0)
            return null;

        var isCompanyLogin = string.Equals(loginType, "Company", StringComparison.OrdinalIgnoreCase);
        var isUserLogin = string.Equals(loginType, "User", StringComparison.OrdinalIgnoreCase);
        if (!isCompanyLogin && !isUserLogin)
            return null;

        var hasUserId = int.TryParse(httpContext.Session.GetString("UserId"), out var userId) && userId > 0;
        if (isUserLogin && !hasUserId)
            return null;

        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            var identity = isCompanyLogin
                ? await ReadCompanyIdentityAsync(connection, companyId, cancellationToken)
                : await ReadUserIdentityAsync(connection, companyId, userId, cancellationToken);
            if (identity is null)
                return null;

            var checkedAtUtc = await ReadDatabaseUtcAsync(connection, cancellationToken);
            var access = await ReadAccessStateAsync(
                connection, companyId, identity.CompanyIsActive, checkedAtUtc, cancellationToken);
            var mapping = await ReadErpMappingAsync(connection, companyId, cancellationToken);
            var authorizationRevision = await ReadAuthorizationRevisionAsync(
                connection, companyId, cancellationToken);

            var result = new CompanyContext(
                companyId,
                identity.CompanyName,
                isCompanyLogin ? "Company" : "User",
                isCompanyLogin ? null : userId,
                identity.Email,
                isCompanyLogin ? "Admin" : identity.Role,
                identity.OnLeave,
                access.State,
                checkedAtUtc,
                access.TrialExpiresAtUtc,
                access.PaidExpiresAtUtc,
                authorizationRevision,
                mapping.SiteUrl,
                mapping.ErpCompany,
                mapping.ConfigurationRevision,
                mapping.IsVerified);

            httpContext.Items[CompanyContext.HttpContextItemKey] = result;
            RefreshValidatedSession(httpContext.Session, result);
            return result;
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            logger.LogError(ex, "Failed to resolve validated company context.");
            return null;
        }
    }

    private static async Task<IdentityRow?> ReadCompanyIdentityAsync(
        SqlConnection connection, int companyId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT Id, CompanyName, OfficialEmail, IsActive
            FROM dbo.Companies
            WHERE Id = @CompanyId;
            """, connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new IdentityRow(reader.GetString(1), reader.GetString(2), "Admin", false, reader.GetBoolean(3))
            : null;
    }

    private static async Task<IdentityRow?> ReadUserIdentityAsync(
        SqlConnection connection, int companyId, int userId, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT c.CompanyName, u.Email, u.Role, u.OnLeave, c.IsActive, u.IsActive
            FROM dbo.Users u
            INNER JOIN dbo.Companies c ON c.Id = u.CompanyId
            WHERE u.Id = @UserId AND u.CompanyId = @CompanyId AND u.IsDeleted = 0;
            """, connection);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || !reader.GetBoolean(5))
            return null;
        return new IdentityRow(
            reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3), reader.GetBoolean(4));
    }

    private static async Task<DateTime> ReadDatabaseUtcAsync(
        SqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("SELECT SYSUTCDATETIME();", connection);
        return (DateTime)(await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("Database UTC time is unavailable."));
    }

    private static async Task<long> ReadAuthorizationRevisionAsync(
        SqlConnection connection, int companyId, CancellationToken cancellationToken)
    {
        await using var exists = new SqlCommand(
            "SELECT CASE WHEN COL_LENGTH(N'dbo.Companies',N'AuthorizationRevision') IS NULL THEN 0 ELSE 1 END;",
            connection);
        if (Convert.ToInt32(await exists.ExecuteScalarAsync(cancellationToken)) == 0)
            return 0;

        await using var command = new SqlCommand(
            "SELECT AuthorizationRevision FROM dbo.Companies WHERE Id=@CompanyId;", connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
    }

    private static async Task<AccessRow> ReadAccessStateAsync(
        SqlConnection connection,
        int companyId,
        bool companyIsActive,
        DateTime checkedAtUtc,
        CancellationToken cancellationToken)
    {
        if (!companyIsActive)
            return new AccessRow(CompanyAccessState.Suspended, null, null);

        await using var exists = new SqlCommand(
            "SELECT CASE WHEN OBJECT_ID(N'dbo.CompanyTrials',N'U') IS NULL THEN 0 ELSE 1 END;", connection);
        if (Convert.ToInt32(await exists.ExecuteScalarAsync(cancellationToken)) == 0)
            return new AccessRow(CompanyAccessState.Legacy, null, null);

        await using var command = new SqlCommand("""
            SELECT ExpiresAtUtc, ActivatedAtUtc, PaidExpiresAtUtc
            FROM dbo.CompanyTrials
            WHERE CompanyId = @CompanyId;
            """, connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return new AccessRow(CompanyAccessState.Legacy, null, null);

        var trialExpiry = reader.GetDateTime(0);
        var activated = !reader.IsDBNull(1);
        DateTime? paidExpiry = reader.IsDBNull(2) ? null : reader.GetDateTime(2);
        if (!activated)
            return new AccessRow(
                trialExpiry <= checkedAtUtc ? CompanyAccessState.TrialExpired : CompanyAccessState.TrialActive,
                trialExpiry,
                null);
        if (paidExpiry is null)
            return new AccessRow(CompanyAccessState.LegacyPaid, trialExpiry, null);
        return new AccessRow(
            paidExpiry <= checkedAtUtc ? CompanyAccessState.PaidExpired : CompanyAccessState.PaidActive,
            trialExpiry,
            paidExpiry);
    }

    private static async Task<MappingRow> ReadErpMappingAsync(
        SqlConnection connection, int companyId, CancellationToken cancellationToken)
    {
        await using var exists = new SqlCommand("""
            SELECT CASE WHEN OBJECT_ID(N'dbo.CompanyErpMappings',N'U') IS NOT NULL
                         AND OBJECT_ID(N'dbo.ErpNextApiConfigurations',N'U') IS NOT NULL
                    THEN 1 ELSE 0 END;
            """, connection);
        if (Convert.ToInt32(await exists.ExecuteScalarAsync(cancellationToken)) == 0)
            return MappingRow.None;

        await using var command = new SqlCommand("""
            SELECT c.SiteUrl, m.ErpNextCompany, c.ConfigurationRevision,
                   CASE WHEN m.IsVerified=1 AND c.IsVerified=1 AND c.IsEnabled=1 THEN 1 ELSE 0 END
            FROM dbo.CompanyErpMappings m
            INNER JOIN dbo.ErpNextApiConfigurations c
                ON c.Id=m.ConfigurationId AND c.CompanyId=m.CompanyId
            WHERE m.CompanyId=@CompanyId;
            """, connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new MappingRow(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt32(3) == 1)
            : MappingRow.None;
    }

    private static void RefreshValidatedSession(ISession session, CompanyContext context)
    {
        session.SetString("CompanyId", context.CompanyId.ToString());
        session.SetString("CompanyName", context.CompanyName);
        session.SetString("LoginType", context.LoginType);
        session.SetString("UserRole", context.Role);
        if (context.UserId is int userId)
            session.SetString("UserId", userId.ToString());
        else
            session.Remove("UserId");
    }

    private sealed record IdentityRow(
        string CompanyName, string Email, string Role, bool OnLeave, bool CompanyIsActive);
    private sealed record AccessRow(
        CompanyAccessState State, DateTime? TrialExpiresAtUtc, DateTime? PaidExpiresAtUtc);
    private sealed record MappingRow(
        string? SiteUrl, string? ErpCompany, long ConfigurationRevision, bool IsVerified)
    {
        public static MappingRow None { get; } = new(null, null, 0, false);
    }
}

