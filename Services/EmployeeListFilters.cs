namespace Erp_Aits.Services;

public static class EmployeeListFilters
{
    public static string NormalizeStatus(string? value, bool supplied)
    {
        if (!supplied) return "Active";
        if (string.IsNullOrWhiteSpace(value) || value.Equals("All", StringComparison.OrdinalIgnoreCase)) return "All";
        return value.Trim();
    }

    public static bool MatchesStatus(string? employeeStatus, string selectedStatus) =>
        selectedStatus.Equals("All", StringComparison.OrdinalIgnoreCase)
        || string.Equals(employeeStatus, selectedStatus, StringComparison.OrdinalIgnoreCase);
}
