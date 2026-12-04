using Erp_Aits.Models;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Services;

public sealed class WorkflowAppAccess(IConfiguration configuration)
{
    public async Task<WorkflowActor> GetAsync(HttpContext context)
    {
        if (!int.TryParse(context.Session.GetString("CompanyId"), out var companyId))
            throw new InvalidOperationException("Sign in to use approvals.");
        using var connection = new SqlConnection(configuration.GetConnectionString("DefaultConnection"));
        await connection.OpenAsync();
        if (context.Session.GetString("LoginType") == "Company")
        {
            using var company = new SqlCommand("SELECT OfficialEmail FROM Companies WHERE Id=@Id AND IsActive=1", connection);
            company.Parameters.AddWithValue("@Id", companyId);
            var email = await company.ExecuteScalarAsync() as string;
            if (string.IsNullOrWhiteSpace(email)) throw new InvalidOperationException("The company account is inactive.");
            return new(email, "Admin", "", true);
        }
        if (!int.TryParse(context.Session.GetString("UserId"), out var userId))
            throw new InvalidOperationException("Sign in to use approvals.");
        using var user = new SqlCommand("""
            SELECT u.Email,u.Role FROM Users u INNER JOIN Companies c ON c.Id=u.CompanyId AND c.IsActive=1
            WHERE u.Id=@Id AND u.CompanyId=@CompanyId AND u.IsActive=1 AND u.IsDeleted=0 AND u.OnLeave=0
            """, connection);
        user.Parameters.AddWithValue("@Id", userId);
        user.Parameters.AddWithValue("@CompanyId", companyId);
        string appEmail, role;
        using (var reader = await user.ExecuteReaderAsync())
        {
            if (!await reader.ReadAsync()) throw new InvalidOperationException("Your account cannot use approvals.");
            appEmail = reader.GetString(0); role = reader.GetString(1);
        }
        using var employee = new SqlCommand("""
            IF OBJECT_ID('dbo.EmployeeAppAccess','U') IS NOT NULL
                SELECT e.ErpNextId FROM EmployeeAppAccess l INNER JOIN Employees e ON e.Id=l.EmployeeId
                WHERE l.UserId=@Id AND l.CompanyId=@CompanyId AND ISNULL(e.IsDeleted,0)=0
                    AND LOWER(e.UserId)=LOWER(l.ErpUserId) AND LOWER(e.Company)=LOWER(l.ErpCompany);
            ELSE SELECT CAST(NULL AS nvarchar(140));
            """, connection);
        employee.Parameters.AddWithValue("@Id", userId);
        employee.Parameters.AddWithValue("@CompanyId", companyId);
        return new(appEmail, role, await employee.ExecuteScalarAsync() as string ?? "", role == "Admin");
    }
}
