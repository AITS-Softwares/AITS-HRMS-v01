using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Services;

public static class PlatformAdminAuthenticationDefaults
{
    public const string Scheme = "HRMS.PlatformAdmin";
    public const string Role = "HRMS.PlatformSuperAdmin";
}

public interface IPlatformAdminSessionValidator
{
    Task<bool> IsValidAsync(string? id, string? securityStamp, CancellationToken cancellationToken = default);
}

public sealed class PlatformAdminSessionValidator(IConfiguration configuration, ILogger<PlatformAdminSessionValidator> logger)
    : IPlatformAdminSessionValidator
{
    private readonly string _connectionString = configuration.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Default database connection is not configured.");

    public async Task<bool> IsValidAsync(
        string? id, string? securityStamp, CancellationToken cancellationToken = default)
    {
        if (!int.TryParse(id, out var adminId) || adminId <= 0 ||
            !Guid.TryParse(securityStamp, out var stamp))
            return false;

        try
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand("""
                IF OBJECT_ID(N'dbo.PlatformAdmins',N'U') IS NULL
                    SELECT CAST(0 AS bit);
                ELSE
                    SELECT CASE WHEN EXISTS (
                        SELECT 1 FROM dbo.PlatformAdmins
                        WHERE Id=@Id AND SecurityStamp=@Stamp AND IsActive=1
                          AND (LockedUntilUtc IS NULL OR LockedUntilUtc<=SYSUTCDATETIME())
                    ) THEN CAST(1 AS bit) ELSE CAST(0 AS bit) END;
                """, connection);
            command.Parameters.AddWithValue("@Id", adminId);
            command.Parameters.AddWithValue("@Stamp", stamp);
            return Convert.ToBoolean(await command.ExecuteScalarAsync(cancellationToken) ?? false);
        }
        catch (SqlException ex)
        {
            logger.LogError(ex, "Could not validate platform administrator session.");
            return false;
        }
    }
}

public static class PlatformAdminAuthenticationExtensions
{
    public static IServiceCollection AddPlatformAdminAuthentication(this IServiceCollection services)
    {
        services.AddScoped<IPlatformAdminSessionValidator, PlatformAdminSessionValidator>();
        services.AddAuthentication()
            .AddCookie(PlatformAdminAuthenticationDefaults.Scheme, options =>
            {
                options.Cookie.Name = "Aits.Hrms.PlatformAdmin";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.LoginPath = "/SuperAdmin/Login";
                options.AccessDeniedPath = "/SuperAdmin/Login";
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = false;
                options.Events = new CookieAuthenticationEvents
                {
                    OnValidatePrincipal = async context =>
                    {
                        var validator = context.HttpContext.RequestServices
                            .GetRequiredService<IPlatformAdminSessionValidator>();
                        var valid = await validator.IsValidAsync(
                            context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier),
                            context.Principal?.FindFirstValue("security_stamp"),
                            context.HttpContext.RequestAborted);
                        if (valid)
                            return;

                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(PlatformAdminAuthenticationDefaults.Scheme);
                    }
                };
            });
        services.AddAuthorization();
        return services;
    }
}
