using Erp_Aits.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

// Keep reads independent of persistence so link checks never create master records.
public sealed class EmployeeMasterConnection
{
    private readonly Func<string, Task<string>> _get;

    public EmployeeMasterConnection(Func<string, Task<string>> get) => _get = get;

    public async Task<JArray> LoadOptionsAsync(
        string doctype,
        string[]? fields = null,
        string? filterField = null,
        string? filterValue = null)
    {
        const int pageSize = 500;
        fields ??= doctype == "Department" ? new[] { "name", "company" } : new[] { "name" };
        if (!string.IsNullOrWhiteSpace(filterField) && string.IsNullOrWhiteSpace(filterValue))
            throw new InvalidOperationException("The ERPNext company mapping is unavailable.");
        var filters = !string.IsNullOrWhiteSpace(filterField)
            ? "&filters=" + Uri.EscapeDataString(JsonConvert.SerializeObject(
                new[] { new object[] { filterField, "=", filterValue! } }))
            : string.Empty;
        var rows = new JArray();
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var start = 0; ; start += pageSize)
        {
            var url = "/api/resource/" + Uri.EscapeDataString(doctype)
                + "?fields=" + Uri.EscapeDataString(JsonConvert.SerializeObject(fields))
                + filters
                + "&order_by=" + Uri.EscapeDataString("name asc")
                + "&limit_start=" + start + "&limit_page_length=" + pageSize;
            var page = JObject.Parse(await _get(url))["data"] as JArray
                ?? throw new InvalidOperationException("ERPNext returned an invalid master list.");
            var added = 0;
            foreach (var row in page.OfType<JObject>())
            {
                var name = row["name"]?.ToString();
                if (!string.IsNullOrWhiteSpace(name) && names.Add(name))
                {
                    rows.Add(row);
                    added++;
                }
            }
            if (page.Count < pageSize) return rows;
            if (added == 0)
                throw new InvalidOperationException("ERPNext did not advance the master list page.");
        }
    }

    public async Task<Dictionary<string, string>> ValidateAsync(Employee employee)
    {
        var errors = new Dictionary<string, string>();
        employee.Company = employee.Company?.Trim() ?? "";
        employee.Department = employee.Department?.Trim() ?? "";
        employee.Designation = employee.Designation?.Trim() ?? "";
        employee.Branch = employee.Branch?.Trim() ?? "";
        var links = new[]
        {
            (Field: "Company", Value: employee.Company),
            (Field: "Department", Value: employee.Department),
            (Field: "Designation", Value: employee.Designation),
            (Field: "Branch", Value: employee.Branch)
        };
        foreach (var link in links)
        {
            if (string.IsNullOrWhiteSpace(link.Value))
            {
                if (link.Field == "Company") errors[link.Field] = "Select a Company.";
                continue;
            }
            // A failed request aborts the save; it is never treated as a valid link.
            var doc = JObject.Parse(await _get("/api/resource/"
                + Uri.EscapeDataString(link.Field) + "/" + Uri.EscapeDataString(link.Value)))["data"] as JObject
                ?? throw new InvalidOperationException("ERPNext did not return the selected " + link.Field + ".");
            if (!string.Equals(doc["name"]?.ToString(), link.Value, StringComparison.Ordinal))
                errors[link.Field] = "The selected " + link.Field + " could not be verified.";
            if (doc["disabled"]?.ToString() is "1" or "True" or "true")
                errors[link.Field] = "The selected " + link.Field + " is disabled.";
            var departmentCompany = doc["company"]?.ToString();
            if (link.Field == "Department" && !string.IsNullOrWhiteSpace(departmentCompany)
                && !string.Equals(departmentCompany, employee.Company, StringComparison.Ordinal))
                errors[link.Field] = "Select a Department belonging to the selected Company.";
        }
        return errors;
    }
}
