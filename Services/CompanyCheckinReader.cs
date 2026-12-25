using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class CompanyCheckinReader(Func<string, Task<string>> get)
{
    public async Task<JArray> ReadAsync(string company, string? employee = null)
    {
        if (string.IsNullOrWhiteSpace(company)) throw new InvalidOperationException("The ERPNext company mapping is unavailable.");
        var reader = new ErpNextListReader(get);
        var filters = ErpNextListReader.Filters(("company", "=", company));
        if (employee != null) filters.Add(new JArray("name", "=", employee));
        var employees = await reader.ReadAsync("Employee", "[\"name\",\"company\"]", filters);
        if (employees.Any(row => row.Value<string>("company") != company))
            throw new InvalidOperationException("ERPNext returned an employee outside the mapped company.");
        var result = new JArray();
        foreach (var chunk in employees.Select(row => row.Value<string>("name")!).Distinct().Chunk(100))
        {
            var allowed = chunk.ToHashSet(StringComparer.Ordinal);
            var rows = await reader.ReadAsync("Employee Checkin",
                "[\"name\",\"employee\",\"employee_name\",\"time\",\"log_type\",\"device_id\",\"skip_auto_attendance\"]",
                ErpNextListReader.Filters(("employee", "in", new JArray(chunk))));
            if (rows.Any(row => !allowed.Contains(row.Value<string>("employee") ?? "")))
                throw new InvalidOperationException("ERPNext returned a check-in outside the permitted employees.");
            foreach (var row in rows) result.Add(row);
        }
        return result;
    }
}
