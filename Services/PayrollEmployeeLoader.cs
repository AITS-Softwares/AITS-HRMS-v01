using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class PayrollEmployeeLoader(Func<string, object, Task<string>> post)
{
    public async Task<JArray> LoadAsync(string id, JObject doc)
    {
        if (doc.Value<string>("name") != id || doc.Value<string>("doctype") != "Payroll Entry" ||
            doc.Value<int?>("docstatus") != 0 || doc.Value<int?>("salary_slips_created") == 1 ||
            doc.Value<int?>("salary_slips_submitted") == 1)
            throw new InvalidOperationException("Employees can only be loaded for a draft payroll before salary slips are created.");

        // Frappe returns the populated child table in docs. The method return
        // value (message) contains attendance information, not payroll rows.
        var response = JObject.Parse(await post("/api/method/run_doc_method", new
        {
            docs = doc.ToString(Formatting.None),
            method = "fill_employee_details"
        }));
        var payroll = (response["docs"] as JArray)?.OfType<JObject>().FirstOrDefault(item =>
            item.Value<string>("doctype") == "Payroll Entry" && item.Value<string>("name") == id);
        if (payroll?["employees"] is not JArray rows || rows.Count == 0 ||
            payroll.Value<int?>("number_of_employees") != rows.Count)
            throw new InvalidOperationException("ERPNext did not return a complete employee list. The saved employees were left unchanged.");

        var employees = new JArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows.OfType<JObject>())
        {
            var employee = row.Value<string>("employee");
            if (string.IsNullOrWhiteSpace(employee) || !ids.Add(employee))
                throw new InvalidOperationException("ERPNext returned a missing or duplicate employee ID.");
            // Let ERPNext assign persistent child names instead of saving temporary IDs.
            var fields = row.Properties().Where(p => p.Name is "employee" or "employee_name" or
                "department" or "designation" or "is_salary_withheld");
            employees.Add(new JObject(fields));
        }
        if (employees.Count != rows.Count) throw new InvalidOperationException("Invalid payroll employee rows.");
        return employees;
    }
}
