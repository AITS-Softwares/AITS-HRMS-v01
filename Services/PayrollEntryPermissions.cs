using Erp_Aits.Models;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Services;

public sealed class PayrollEntryPermissions(IConfiguration configuration, ILogger<PayrollEntryPermissions> logger)
{
    public async Task<PayrollEntryAccess> GetAsync(HttpContext context, bool salarySlip = false)
    {
        var user = context.Session.GetString("UserId");
        var company = context.Session.GetString("CompanyId");
        if (string.IsNullOrWhiteSpace(user) && string.IsNullOrWhiteSpace(company)) return new(false, false, false, "");
        var tenant = context.GetCompanyContext();
        if (tenant?.HasVerifiedErpMapping != true) return new(false, false, false, "");
        var erpCompany = tenant.ErpNextCompany!.Trim();
        var role = context.Session.GetString("UserRole");
        if (string.Equals(context.Session.GetString("LoginType"), "Company", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Company Admin", StringComparison.OrdinalIgnoreCase))
            return new(true, true, true, erpCompany);
        if (!int.TryParse(user, out var userId) || !int.TryParse(company, out var companyId)) return new(false, false, false, "");
        try
        {
            using var connection = new SqlConnection(configuration.GetConnectionString("DefaultConnection"));
            await connection.OpenAsync(context.RequestAborted);
            using var command = new SqlCommand(@"
                SELECT c.CompanyName,
                    MAX(CASE WHEN ISNULL(up.CanView, 0) = 1 OR ISNULL(rp.CanView, 0) = 1 THEN 1 ELSE 0 END) CanView,
                    MAX(CASE WHEN ISNULL(up.CanEdit, 0) = 1 OR ISNULL(rp.CanEdit, 0) = 1 THEN 1 ELSE 0 END) CanEdit,
                    MAX(CASE WHEN ISNULL(up.CanDelete, 0) = 1 OR ISNULL(rp.CanDelete, 0) = 1 THEN 1 ELSE 0 END) CanDelete
                FROM Users u
                INNER JOIN Companies c ON c.Id = u.CompanyId AND c.Id = @CompanyId
                INNER JOIN Permissions p ON p.ControllerName = 'HR'
                    AND ((@Slip = 0 AND p.ActionName IN ('PayrollEntry', 'PayrollEntryDetails', 'SalaryPayout'))
                      OR (@Slip = 1 AND p.ActionName IN ('SalarySlip', 'SalarySlipDetails'))) AND p.IsActive = 1
                LEFT JOIN UserPermissions up ON up.UserId = u.Id AND up.PermissionId = p.Id
                LEFT JOIN RolePermissions rp ON rp.RoleName = u.[Role] AND rp.PermissionId = p.Id
                WHERE u.Id = @UserId AND u.IsActive = 1
                GROUP BY c.CompanyName", connection) { CommandTimeout = 10 };
            command.Parameters.AddWithValue("@UserId", userId);
            command.Parameters.AddWithValue("@Slip", salarySlip);
            command.Parameters.AddWithValue("@CompanyId", companyId);
            using var reader = await command.ExecuteReaderAsync(context.RequestAborted);
            if (await reader.ReadAsync(context.RequestAborted) && !reader.IsDBNull(0))
                return new(reader.GetInt32(1) == 1, reader.GetInt32(2) == 1, reader.GetInt32(3) == 1, erpCompany);
        }
        catch (Exception ex) { logger.LogWarning(ex, "Payroll action permissions could not be loaded."); }
        return new(false, false, false, "");
    }
}
