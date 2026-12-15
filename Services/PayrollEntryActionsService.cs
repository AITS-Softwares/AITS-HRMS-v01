using System.Collections.Concurrent;
using Erp_Aits.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class PayrollEntryActionsService(
    Func<string, Task<string>> get,
    Func<string, object, Task<string>> post,
    Func<string, Task<string>> delete,
    string tenantScope = "isolated-test")
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    public static readonly string[] Actions = ["edit", "export", "assign", "clear-assignment", "assignment-rule", "tags", "submit", "cancel", "delete", "payout"];
    public static readonly string[] EditableFields = ["branch", "department", "designation", "cost_center", "project", "payment_account", "payroll_payable_account"];

    public static string[] ValidateSelection(IEnumerable<string>? ids)
    {
        var selected = (ids ?? []).Select(id => id?.Trim() ?? "").Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
        if (selected.Length is < 1 or > 100 || selected.Any(id => id.Length > 140 || id.Any(char.IsControl)))
            throw new InvalidOperationException("Select between 1 and 100 Payroll Entries.");
        return selected;
    }

    public async Task<JObject> LoadAsync(string id, string? company)
    {
        var doc = JObject.Parse(await get("/api/resource/Payroll%20Entry/" + Uri.EscapeDataString(id)))["data"] as JObject
            ?? throw new InvalidOperationException("Payroll Entry was not returned by ERPNext.");
        if (doc["name"]?.ToString() != id) throw new InvalidOperationException("ERPNext returned a different Payroll Entry.");
        if (company != null && !string.Equals(company, doc["company"]?.ToString(), StringComparison.Ordinal))
            throw new InvalidOperationException("This Payroll Entry belongs to another company.");
        return doc;
    }

    public async Task<PayrollEntryActionResult> ExecuteAsync(string id, string action, string? value, string? company, string? field = null)
    {
        var gate = Gates.GetOrAdd(tenantScope + ":" + id, _ => new SemaphoreSlim(1));
        if (!await gate.WaitAsync(0)) return new(id, false, "This Payroll Entry is already being processed. Refresh before retrying.");
        try
        {
            if (!Actions.Contains(action) || action == "export") throw new InvalidOperationException("Choose a supported payroll action.");
            var doc = await LoadAsync(id, company);
            var status = doc["docstatus"]?.Value<int?>() ?? -1;
            if (status is < 0 or > 2) throw new InvalidOperationException("ERPNext did not return a valid document status.");
            switch (action)
            {
                case "edit":
                    if (status != 0) throw new InvalidOperationException("Only draft Payroll Entries can be bulk edited.");
                    if (field == null || !EditableFields.Contains(field)) throw new InvalidOperationException("Choose an editable payroll field.");
                    value = value?.Trim() ?? "";
                    if (value.Length > 140 || value.Any(char.IsControl)) throw new InvalidOperationException("Enter a value of at most 140 characters.");
                    if (field == "payroll_payable_account" && value.Length == 0) throw new InvalidOperationException("Payroll Payable Account cannot be cleared.");
                    await post("/api/method/frappe.client.set_value", new { doctype = "Payroll Entry", name = id, fieldname = field, value });
                    var edited = await LoadAsync(id, company);
                    if ((edited[field]?.ToString() ?? "") != value) throw new InvalidOperationException("The edited value could not be confirmed in ERPNext. Refresh before retrying.");
                    return new(id, true, "Draft Payroll Entry updated.");
                case "submit":
                    if (status != 0) throw new InvalidOperationException("Only draft Payroll Entries can be submitted.");
                    await post("/api/method/frappe.client.submit", new { doc });
                    var submitted = await LoadAsync(id, company);
                    if (submitted["docstatus"]?.Value<int?>() != 1)
                        throw new InvalidOperationException("Submission is not confirmed. Refresh the entry in ERPNext before retrying.");
                    return new(id, true, "Payroll Entry submitted. Salary-slip processing may continue in ERPNext.");
                case "cancel":
                    if (status != 1) throw new InvalidOperationException("Only submitted Payroll Entries can be cancelled.");
                    await post("/api/method/frappe.client.cancel", new { doctype = "Payroll Entry", name = id });
                    var cancelled = await LoadAsync(id, company);
                    return new(id, true, cancelled["docstatus"]?.Value<int?>() == 2
                        ? "Payroll Entry cancelled." : "Cancellation requested. ERPNext may finish it in the background; refresh before retrying.");
                case "delete":
                    if (status != 0) throw new InvalidOperationException("Only draft Payroll Entries can be deleted here.");
                    if ((await SalarySlipsAsync(id)).Count > 0)
                        throw new InvalidOperationException("Linked Salary Slips exist. Review them in ERPNext before deleting this entry.");
                    await delete("/api/resource/Payroll%20Entry/" + Uri.EscapeDataString(id));
                    return new(id, true, "Draft Payroll Entry deleted.");
                case "assign":
                    var users = Values(value);
                    if (users.Length == 0) throw new InvalidOperationException("Enter at least one ERPNext user email.");
                    foreach (var user in users)
                    {
                        var userDoc = JObject.Parse(await get("/api/resource/User/" + Uri.EscapeDataString(user)))["data"] as JObject;
                        if (userDoc?["enabled"]?.Value<int?>() != 1 || userDoc["name"]?.ToString() != user || user == "Guest")
                            throw new InvalidOperationException("Select enabled ERPNext users. Guest cannot be assigned payroll entries.");
                    }
                    await post("/api/method/frappe.desk.form.assign_to.add", new
                    { doctype = "Payroll Entry", name = id, assign_to = JsonConvert.SerializeObject(users), description = "Review Payroll Entry " + id });
                    return new(id, true, "Assigned to the selected ERPNext users.");
                case "clear-assignment":
                    var assigned = doc["_assign"] is JArray array ? array
                        : string.IsNullOrWhiteSpace(doc["_assign"]?.ToString()) ? new JArray() : JArray.Parse(doc["_assign"]!.ToString());
                    foreach (var user in assigned.Values<string>().Where(user => !string.IsNullOrWhiteSpace(user)))
                        await post("/api/method/frappe.desk.form.assign_to.remove", new { doctype = "Payroll Entry", name = id, assign_to = user });
                    return new(id, true, assigned.Count == 0 ? "No current assignments." : "Assignments cleared.");
                case "assignment-rule":
                    await post("/api/method/frappe.automation.doctype.assignment_rule.assignment_rule.bulk_apply",
                        new { doctype = "Payroll Entry", docnames = JsonConvert.SerializeObject(new[] { id }) });
                    return new(id, true, "ERPNext evaluated its configured assignment rules. No assignment is made if no rule matches.");
                case "tags":
                    var tags = Values(value);
                    if (tags.Length == 0) throw new InvalidOperationException("Enter at least one tag.");
                    await post("/api/method/frappe.desk.doctype.tag.tag.add_tags",
                        new { dt = "Payroll Entry", docs = JsonConvert.SerializeObject(new[] { id }), tags = JsonConvert.SerializeObject(tags) });
                    return new(id, true, "Tags added.");
                case "payout":
                    if (status == 2) throw new InvalidOperationException("Cancelled Payroll Entries cannot prepare salary payouts.");
                    var existing = await BankEntryAsync(id);
                    if (existing != null) return new(id, true, "A payout bank/cash entry already exists. No duplicate was created.", existing["name"]?.ToString());
                    if (string.IsNullOrWhiteSpace(doc["payment_account"]?.ToString()) || string.IsNullOrWhiteSpace(doc["payroll_payable_account"]?.ToString()))
                        throw new InvalidOperationException("Set the Payment Account and Payroll Payable Account first.");
                    var slips = await SalarySlipsAsync(id);
                    var expected = (doc["employees"] as JArray ?? []).Select(row => row["employee"]?.ToString()).Where(name => !string.IsNullOrWhiteSpace(name)).ToHashSet();
                    var actual = slips.Select(row => row["employee"]?.ToString()).ToHashSet();
                    if (expected.Count == 0 || slips.Count == 0 || slips.Any(slip => slip["docstatus"]?.Value<int?>() != 1) || !expected.IsSubsetOf(actual))
                        throw new InvalidOperationException("Complete Salary Slip submission for all employees before preparing payout.");
                    // ERPNext's bank-entry method creates a draft journal, not a transfer.
                    // Do not retry this POST automatically if the connection is interrupted.
                    await post("/api/v2/document/Payroll%20Entry/" + Uri.EscapeDataString(id) + "/method/make_bank_entry",
                        new { for_withheld_salaries = false });
                    var bankEntry = await BankEntryAsync(id);
                    if (bankEntry == null) throw new InvalidOperationException("A payout draft could not be confirmed. Check ERPNext before retrying.");
                    return new(id, true, bankEntry["docstatus"]?.Value<int?>() == 0
                        ? "Draft payout bank/cash entry prepared. Review before posting."
                        : "A bank/cash entry exists in ERPNext. Review its posting status.", bankEntry["name"]?.ToString());
            }
            throw new InvalidOperationException("Unsupported payroll action.");
        }
        catch (Exception ex)
        {
            return new(id, false, ex is InvalidOperationException ? ex.Message
                : "ERPNext rejected the action or the connection failed. Review the entry and permissions before retrying.");
        }
        finally { gate.Release(); }
    }

    private static string[] Values(string? value)
    {
        var values = (value ?? "").Split(',').Select(item => item.Trim()).Where(item => item.Length > 0).Distinct().ToArray();
        if (values.Length > 10 || values.Any(item => item.Length > 140 || item.Any(char.IsControl)))
            throw new InvalidOperationException("Enter up to 10 values, each at most 140 characters.");
        return values;
    }

    private async Task<JArray> SalarySlipsAsync(string id)
    {
        var results = new JArray();
        for (var start = 0; ; start += 500)
        {
            var filters = new JArray(new JArray("payroll_entry", "=", id), new JArray("docstatus", "!=", 2));
            var response = JObject.Parse(await get("/api/resource/Salary%20Slip?fields="
                + Uri.EscapeDataString("[\"name\",\"employee\",\"docstatus\"]") + "&filters=" + Uri.EscapeDataString(filters.ToString(Formatting.None))
                + "&order_by=name%20asc&limit_start=" + start + "&limit_page_length=500"));
            var rows = response["data"] as JArray ?? throw new InvalidOperationException("Salary Slip status could not be verified.");
            foreach (var row in rows) results.Add(row);
            if (rows.Count < 500) return results;
        }
    }

    private async Task<JObject?> BankEntryAsync(string id)
    {
        var filters = new JArray(new JArray("docstatus", "!=", 2), new JArray("voucher_type", "in", new JArray("Bank Entry", "Cash Entry")),
            new JArray("Journal Entry Account", "reference_type", "=", "Payroll Entry"),
            new JArray("Journal Entry Account", "reference_name", "=", id));
        var response = JObject.Parse(await get("/api/resource/Journal%20Entry?fields=" + Uri.EscapeDataString("[\"name\",\"docstatus\"]")
            + "&filters=" + Uri.EscapeDataString(filters.ToString(Formatting.None)) + "&limit_page_length=1"));
        var rows = response["data"] as JArray ?? throw new InvalidOperationException("Existing payout entries could not be checked.");
        return rows.OfType<JObject>().FirstOrDefault();
    }
}
