using Erp_Aits.Models;
using Newtonsoft.Json.Linq;
using System.Globalization;
using System.Collections.Concurrent;

namespace Erp_Aits.Services;

public sealed class SalarySlipActions(Func<string, Task<string>> get, Func<string, object, Task<string>> post,
    Func<string, object, Task<string>> put, Func<string, Task<string>> delete)
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private static string PathFor(string id) => "/api/resource/Salary%20Slip/" + Uri.EscapeDataString(id);

    public async Task<JObject> LoadAsync(string id, PayrollEntryAccess access)
    {
        if (!access.CanView || string.IsNullOrWhiteSpace(id) || id.Length > 140 || id.Any(char.IsControl) || id is "." or "..")
            throw new InvalidOperationException("Select an accessible salary slip.");
        var doc = JObject.Parse(await get(PathFor(id)))["data"] as JObject;
        if (doc == null || doc.Value<string>("name") != id || doc.Value<string>("doctype") != "Salary Slip" ||
            access.Company != null && doc.Value<string>("company") != access.Company)
            throw new InvalidOperationException("This salary slip is unavailable for your company.");
        return doc;
    }

    public async Task<HashSet<string>> AllowedAsync(JObject doc, PayrollEntryAccess access)
    {
        var rights = JObject.Parse(await get("/api/method/frappe.client.get_doc_permissions?doctype=Salary%20Slip&docname="
            + Uri.EscapeDataString(doc.Value<string>("name")!)))["message"]?["permissions"] as JObject
            ?? throw new InvalidOperationException("Salary slip permissions are unavailable.");
        bool Has(string key) => rights.Value<int?>(key) == 1;
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        if (!access.CanView || !Has("read")) return allowed;
        if (Has("print")) allowed.Add("print");
        if (Has("email")) allowed.Add("email");
        var status = doc.Value<int?>("docstatus");
        if (status == 0 && access.CanEdit && Has("write")) allowed.Add("save");
        if (status == 0 && access.CanEdit && Has("submit")) allowed.Add("submit");
        if (status == 1 && access.CanEdit && Has("cancel")) allowed.Add("cancel");
        if (status == 2 && access.CanEdit && Has("create") && Has("amend")) allowed.Add("amend");
        if (status is 0 or 2 && access.CanDelete && Has("delete")) allowed.Add("delete");
        return allowed;
    }

    private static decimal Amount(string value)
    {
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) || number < 0)
            throw new InvalidOperationException("Enter a non-negative amount or number of days.");
        return number;
    }

    private static JObject Changes(JObject doc, IFormCollection form)
    {
        if (!DateOnly.TryParseExact(form["posting_date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new InvalidOperationException("Enter a valid posting date.");
        var patch = new JObject { ["posting_date"] = form["posting_date"].ToString() };
        foreach (var key in new[] { "letter_head", "bank_name", "bank_account_no" })
            if (form.ContainsKey(key)) patch[key] = form[key].ToString().Trim();
        foreach (var key in new[] { "deduct_tax_for_unclaimed_employee_benefits", "deduct_tax_for_unsubmitted_tax_exemption_proof" })
            patch[key] = form.ContainsKey(key) ? 1 : 0;
        if (form.ContainsKey("leave_without_pay")) patch["leave_without_pay"] = Amount(form["leave_without_pay"].ToString());
        if (string.IsNullOrWhiteSpace(doc.Value<string>("payroll_entry")))
        {
            if (!DateOnly.TryParseExact(form["start_date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !DateOnly.TryParseExact(form["end_date"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) || end < start)
                throw new InvalidOperationException("Check the salary slip period.");
            foreach (var key in new[] { "start_date", "end_date", "payroll_frequency" }) patch[key] = form[key].ToString();
        }
        foreach (var key in new[] { "earnings", "deductions" })
        {
            if (doc[key] is not JArray rows || rows.Count == 0) continue;
            var amounts = form[key];
            if (amounts.Count != rows.Count) throw new InvalidOperationException("The salary components changed. Refresh before saving.");
            var updated = (JArray)rows.DeepClone();
            for (var i = 0; i < rows.Count; i++) updated[i]["amount"] = Amount(amounts[i] ?? "");
            if (!JToken.DeepEquals(rows, updated)) patch[key] = updated;
        }
        return patch;
    }

    public async Task<string?> ExecuteAsync(string id, string operation, string modified, PayrollEntryAccess access, IFormCollection form)
    {
        var gate = Gates.GetOrAdd(id, _ => new SemaphoreSlim(1));
        if (!await gate.WaitAsync(0)) throw new InvalidOperationException("This salary slip is being processed.");
        try
        {
            var doc = await LoadAsync(id, access);
            if (string.IsNullOrWhiteSpace(modified) || doc.Value<string>("modified") != modified)
                throw new InvalidOperationException("The salary slip changed. Review the latest version before continuing.");
            if (!(await AllowedAsync(doc, access)).Contains(operation))
                throw new InvalidOperationException("This action is unavailable for your permissions or the current slip status.");
            switch (operation)
            {
                case "save":
                    var patch = Changes(doc, form);
                    patch["modified"] = modified;
                    await put(PathFor(id), patch);
                    break;
                case "submit":
                    await post("/api/method/frappe.client.submit", new { doc });
                    break;
                case "cancel":
                    await post("/api/method/frappe.client.cancel", new { doctype = "Salary Slip", name = id });
                    break;
                case "delete":
                    await delete(PathFor(id));
                    return null;
                case "amend":
                    var draft = new JObject { ["doctype"] = "Salary Slip", ["docstatus"] = 0, ["amended_from"] = id };
                    foreach (var key in new[] { "employee", "employee_name", "company", "posting_date", "letter_head", "currency",
                        "exchange_rate", "start_date", "end_date", "salary_structure", "payroll_entry", "payroll_frequency",
                        "mode_of_payment", "salary_slip_based_on_timesheet", "leave_without_pay", "hour_rate", "bank_name",
                        "bank_account_no", "deduct_tax_for_unclaimed_employee_benefits", "deduct_tax_for_unsubmitted_tax_exemption_proof" })
                        if (doc[key] != null) draft[key] = doc[key]!.DeepClone();
                    foreach (var key in new[] { "earnings", "deductions", "timesheets" })
                        if (doc[key] is JArray rows)
                            draft[key] = new JArray(rows.OfType<JObject>().Select(row => new JObject(row.Properties().Where(p =>
                                p.Name is not ("name" or "parent" or "owner" or "creation" or "modified" or "modified_by" or "docstatus" or "idx")))));
                    var created = JObject.Parse(await post("/api/method/frappe.client.insert", new { doc = draft }))["message"];
                    var newId = created?.Value<string>("name");
                    if (string.IsNullOrWhiteSpace(newId) || newId == id || created?.Value<string>("amended_from") != id || created.Value<int?>("docstatus") != 0)
                        throw new InvalidOperationException("Check the salary slip list before retrying. The amendment could not be confirmed.");
                    return newId;
                default: throw new InvalidOperationException("Unknown salary slip action.");
            }
            return id;
        }
        finally { gate.Release(); }
    }
}
