using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed record PayrollSlipConflict(string Employee, string Slip, string Status)
{
    public static async Task<List<PayrollSlipConflict>> FindAsync(Func<string, Task<string>> get, JObject payroll)
    {
        var conflicts = new List<PayrollSlipConflict>();
        if (payroll.Value<int?>("docstatus") != 0 || payroll["employees"] is not JArray employees)
            return conflicts;

        var ids = employees.Select(row => row.Value<string>("employee"))
            .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal);
        var reader = new ErpNextListReader(get);
        // Match ERPNext's before_submit check, including standalone draft slips.
        foreach (var batch in ids.Chunk(40))
        {
            var slips = await reader.ReadAsync("Salary Slip", "[\"name\",\"employee\",\"docstatus\"]",
                ErpNextListReader.Filters(("employee", "in", new JArray(batch)),
                    ("start_date", "=", payroll.Value<string>("start_date") ?? ""),
                    ("end_date", "=", payroll.Value<string>("end_date") ?? ""),
                    ("docstatus", "!=", 2)));
            foreach (var slip in slips)
                conflicts.Add(new(slip.Value<string>("employee")!, slip.Value<string>("name")!,
                    slip.Value<int>("docstatus") == 1 ? "Submitted" : "Draft"));
        }
        return conflicts;
    }
}
