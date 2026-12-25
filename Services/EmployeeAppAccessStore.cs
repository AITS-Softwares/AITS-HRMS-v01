using System.Data;
using System.Security.Cryptography;
using System.Text;
using Erp_Aits.Models;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Services;

// Stores only app login links. ERPNext users and passwords are not changed.
public sealed class EmployeeAppAccessStore(IConfiguration configuration)
{
    public sealed record LoginLink(int UserId, string Email, string ErpUserId);
    private SqlConnection Open()
    {
        var connection = new SqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        try
        {
            using var command = new SqlCommand("""
                IF OBJECT_ID('dbo.EmployeeAppAccess','U') IS NULL
                BEGIN
                    SET XACT_ABORT ON;
                    BEGIN TRANSACTION;
                    DECLARE @result int;
                    EXEC @result=sp_getapplock @Resource='HRMS.EmployeeAppAccess.Schema', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
                    IF @result < 0 THROW 50001, 'Employee app access setup is busy. Try again.', 1;
                    IF OBJECT_ID('dbo.EmployeeAppAccess','U') IS NULL
                        CREATE TABLE dbo.EmployeeAppAccess (
                            EmployeeId int NOT NULL PRIMARY KEY,
                            UserId int NOT NULL UNIQUE,
                            CompanyId int NOT NULL,
                            ErpUserId nvarchar(140) NOT NULL,
                            ErpCompany nvarchar(140) NOT NULL,
                            CreatedAt datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
                        );
                    COMMIT TRANSACTION;
                END
                """, connection);
            command.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    public void CheckCompany(Employee employee, int companyId)
    {
        using var connection = Open();
        // This project uses one ERPNext business connection. The app company's
        // display name is not an ERPNext Company identifier.
        using var command = new SqlCommand("""
            SELECT COUNT(*) FROM Companies WHERE Id=@CompanyId AND IsActive=1
                AND NOT EXISTS (SELECT 1 FROM EmployeeAppAccess WHERE EmployeeId=@EmployeeId AND CompanyId<>@CompanyId);
            """, connection);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        command.Parameters.AddWithValue("@EmployeeId", employee.Id);
        if (Convert.ToInt32(command.ExecuteScalar()) != 1)
            throw new InvalidOperationException("This employee's app access cannot be managed by your company account.");
    }

    public LoginLink? Get(int employeeId, int companyId)
    {
        using var connection = Open();
        using var command = new SqlCommand("""
            SELECT u.Id,u.Email,l.ErpUserId FROM EmployeeAppAccess l
            INNER JOIN Users u ON u.Id=l.UserId AND u.CompanyId=l.CompanyId AND u.IsDeleted=0
            WHERE l.EmployeeId=@EmployeeId AND l.CompanyId=@CompanyId
            """, connection);
        command.Parameters.AddWithValue("@EmployeeId", employeeId);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetInt32(0), reader.GetString(1), reader.GetString(2)) : null;
    }

    public int Create(Employee employee, int companyId, string erpUserId, string email, string password, string role, string actor, bool isActive = true, bool onLeave = false)
    {
        CheckCompany(employee, companyId);
        if (!new[] { "User", "Manager", "Admin", "Viewer" }.Contains(role)) throw new InvalidOperationException("Select a valid app role.");
        if (password.Length < 6 || password.Length > 100) throw new InvalidOperationException("Use a password between 6 and 100 characters.");
        using var connection = Open();
        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        CompanyUserCapacityService.AssertCanCreate(connection, transaction, companyId);
        using var existing = new SqlCommand("""
            SELECT COUNT(*) FROM Users WITH (UPDLOCK,HOLDLOCK)
            WHERE LOWER(Email)=LOWER(@Email) AND IsDeleted=0;
            """, connection, transaction);
        existing.Parameters.AddWithValue("@Email", email);
        if (Convert.ToInt32(existing.ExecuteScalar()) > 0)
            throw new InvalidOperationException("This User ID already has an app account. Manage its password and role under Users.");
        using var linked = new SqlCommand("""
            SELECT COUNT(*) FROM EmployeeAppAccess l WITH (UPDLOCK,HOLDLOCK)
            INNER JOIN Users u ON u.Id=l.UserId AND u.IsDeleted=0
            WHERE l.EmployeeId=@EmployeeId;
            """, connection, transaction);
        linked.Parameters.AddWithValue("@EmployeeId", employee.Id);
        if (Convert.ToInt32(linked.ExecuteScalar()) > 0)
            throw new InvalidOperationException("This employee already has an app login. Manage it under Users.");
        var hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(password + (configuration["AppSettings:Salt"] ?? "DefaultSalt"))));
        using var save = new SqlCommand("""
            INSERT INTO Users (Name,Email,PasswordHash,Role,IsActive,OnLeave,CreatedBy,CompanyId)
            VALUES (@Name,@Email,@Hash,@Role,@IsActive,@OnLeave,@Actor,@CompanyId);
            DECLARE @UserId int=CAST(SCOPE_IDENTITY() AS int);
            DELETE FROM EmployeeAppAccess WHERE EmployeeId=@EmployeeId
                AND NOT EXISTS (SELECT 1 FROM Users WHERE Users.Id=EmployeeAppAccess.UserId AND IsDeleted=0);
            INSERT INTO EmployeeAppAccess (EmployeeId,UserId,CompanyId,ErpUserId,ErpCompany)
            VALUES (@EmployeeId,@UserId,@CompanyId,@ErpUserId,@ErpCompany);
            SELECT @UserId;
            """, connection, transaction);
        save.Parameters.AddWithValue("@Name", employee.FullName);
        save.Parameters.AddWithValue("@Email", email);
        save.Parameters.AddWithValue("@Hash", hash);
        save.Parameters.AddWithValue("@Role", role);
        save.Parameters.AddWithValue("@IsActive", isActive);
        save.Parameters.AddWithValue("@OnLeave", onLeave);
        save.Parameters.AddWithValue("@Actor", actor);
        save.Parameters.AddWithValue("@CompanyId", companyId);
        save.Parameters.AddWithValue("@EmployeeId", employee.Id);
        save.Parameters.AddWithValue("@ErpUserId", erpUserId);
        save.Parameters.AddWithValue("@ErpCompany", employee.Company);
        var userId = Convert.ToInt32(save.ExecuteScalar());
        transaction.Commit();
        return userId;
    }

    public void SetEmployeeSession(HttpContext context, int userId, int companyId)
    {
        // Logging in must not create tables or query employee columns for an
        // existing app account that has no employee access link.
        using var connection = new SqlConnection(configuration.GetConnectionString("DefaultConnection"));
        connection.Open();
        using var table = new SqlCommand("SELECT OBJECT_ID('dbo.EmployeeAppAccess','U')", connection);
        if (table.ExecuteScalar() is null or DBNull) return;
        using var link = new SqlCommand("SELECT COUNT(*) FROM dbo.EmployeeAppAccess WHERE UserId=@UserId AND CompanyId=@CompanyId", connection);
        link.Parameters.AddWithValue("@UserId", userId);
        link.Parameters.AddWithValue("@CompanyId", companyId);
        if (Convert.ToInt32(link.ExecuteScalar()) == 0) return;
        using var command = new SqlCommand("""
            SELECT e.Id,e.EmployeeCode,e.ErpNextId,e.FullName,e.Company,l.ErpUserId,
                CASE WHEN e.Id IS NOT NULL AND ISNULL(e.IsDeleted,0)=0
                    AND LOWER(ISNULL(e.UserId,''))=LOWER(l.ErpUserId)
                    AND LOWER(e.Company)=LOWER(l.ErpCompany) AND c.IsActive=1 THEN 1 ELSE 0 END Valid
            FROM EmployeeAppAccess l
            LEFT JOIN Employees e ON e.Id=l.EmployeeId
            LEFT JOIN Companies c ON c.Id=l.CompanyId
            WHERE l.UserId=@UserId AND l.CompanyId=@CompanyId
            """, connection);
        command.Parameters.AddWithValue("@UserId", userId);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return; // Existing app accounts without an employee link keep their login.
        if (reader.GetInt32(reader.GetOrdinal("Valid")) != 1)
            throw new InvalidOperationException("The employee User ID link has changed. Contact your company administrator.");
        context.Session.SetString("EmployeeId", reader["Id"].ToString()!);
        context.Session.SetString("EmployeeCode", reader["EmployeeCode"] as string ?? "");
        context.Session.SetString("EmployeeErpNextId", reader["ErpNextId"] as string ?? "");
        context.Session.SetString("EmployeeName", reader["FullName"] as string ?? "");
        context.Session.SetString("CompanyName", reader["Company"] as string ?? "");
        context.Session.SetString("ErpNextUserId", reader["ErpUserId"] as string ?? "");
    }
}
