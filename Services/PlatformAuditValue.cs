using System.Text.Json;

namespace Erp_Aits.Services;

public static class PlatformAuditValue
{
    // SQL Server ISJSON(value) accepts objects/arrays, but not scalar strings.
    public static string Serialize(string value) => JsonSerializer.Serialize(new { value });
}
