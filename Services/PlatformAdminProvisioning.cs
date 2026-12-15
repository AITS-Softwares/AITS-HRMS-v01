using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Services;

public static class PlatformAdminProvisioning
{
    public static async Task<int> RunAsync(string[] args, IConfiguration configuration)
    {
        if (args.Length != 2 || !string.Equals(args[0], "--provision-super-admin", StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Usage: dotnet run -- --provision-super-admin admin@example.com");
            return 2;
        }

        var email=args[1].Trim().ToLowerInvariant();
        if(email.Length>320 || !new EmailAddressAttribute().IsValid(email))
        {
            Console.Error.WriteLine("Enter a valid administrator email address.");
            return 2;
        }
        Console.Write("New password (12-100 characters): ");
        var password=ReadSecret();
        Console.WriteLine();
        if(password.Length is <12 or >100)
        {
            Console.Error.WriteLine("Password length must be between 12 and 100 characters.");
            return 2;
        }

        var connectionString=configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Default database connection is not configured.");
        await using var connection=new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction=(SqlTransaction)await connection.BeginTransactionAsync();
        await using var command=new SqlCommand("""
            IF OBJECT_ID(N'dbo.PlatformAdmins',N'U') IS NULL
                THROW 51090,'Apply platform migration 005 before provisioning.',1;
            IF EXISTS(SELECT 1 FROM dbo.PlatformAdmins WHERE Email=@Email)
                THROW 51091,'This platform administrator already exists.',1;
            INSERT dbo.PlatformAdmins(Email,PasswordHash,SecurityStamp)
            VALUES(@Email,@Hash,NEWID());
            """,connection,transaction);
        command.Parameters.AddWithValue("@Email",email);
        command.Parameters.AddWithValue("@Hash",new PasswordHasher<string>().HashPassword(email,password));
        try
        {
            await command.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
            Console.WriteLine("Super administrator created.");
            return 0;
        }
        catch(SqlException ex)
        {
            await transaction.RollbackAsync();
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static string ReadSecret()
    {
        var value=new System.Text.StringBuilder();
        while(true)
        {
            var key=Console.ReadKey(intercept:true);
            if(key.Key==ConsoleKey.Enter) return value.ToString();
            if(key.Key==ConsoleKey.Backspace && value.Length>0) { value.Length--; continue; }
            if(!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
        }
    }
}
