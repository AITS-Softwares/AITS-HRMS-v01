using Microsoft.Data.SqlClient;

namespace Erp_Aits.Services;

public static class CompanyUserCapacityService
{
    public static void AssertCanCreate(SqlConnection connection, SqlTransaction transaction, int companyId)
    {
        using var lockCommand = new SqlCommand("""
            DECLARE @result int;
            EXEC @result=sys.sp_getapplock @Resource=@Resource, @LockMode=N'Exclusive',
                @LockOwner=N'Transaction', @LockTimeout=10000;
            SELECT @result;
            """, connection, transaction);
        lockCommand.Parameters.AddWithValue("@Resource", $"HRMS.CompanyUserCapacity.{companyId}");
        if (Convert.ToInt32(lockCommand.ExecuteScalar()) < 0)
            throw new InvalidOperationException("User capacity is being updated. Please try again.");

        using var command = new SqlCommand("""
            SELECT CASE
                WHEN t.CompanyId IS NULL THEN NULL
                WHEN t.ActivatedAtUtc IS NOT NULL AND t.PaidUserLimit IS NULL THEN NULL
                WHEN t.ActivatedAtUtc IS NOT NULL THEN t.PaidUserLimit
                ELSE t.TrialUserLimit END AS UserLimit,
                (SELECT COUNT_BIG(*) FROM dbo.Users u WITH (UPDLOCK,HOLDLOCK)
                 WHERE u.CompanyId=@CompanyId AND u.IsDeleted=0) AS CurrentUsers
            FROM dbo.Companies c WITH (UPDLOCK,HOLDLOCK)
            LEFT JOIN dbo.CompanyTrials t ON t.CompanyId=c.Id
            WHERE c.Id=@CompanyId AND c.IsActive=1;
            """, connection, transaction);
        command.Parameters.AddWithValue("@CompanyId", companyId);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new InvalidOperationException("The company account is unavailable.");
        if (!reader.IsDBNull(0) && reader.GetInt64(1) >= reader.GetInt32(0))
            throw new InvalidOperationException($"Your plan allows {reader.GetInt32(0)} app users. Delete an unused user or request a higher allowance.");
    }
}
