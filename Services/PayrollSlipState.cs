using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed record PayrollSlipState(bool HasSlips, bool Submitted, string? Journal, string? Blocker)
{
    public const string PaymentAccountRequired = "Select a Payment Account under Accounting and Payment, then click Update before preparing payout.";
    public bool CanSubmit => !Submitted && Blocker == null;
    private static bool HasZeroNetPay(JArray slips) =>
        slips.Count > 0 && slips.All(s => s.Value<decimal?>("net_pay") == 0m);

    public static async Task<PayrollSlipState> ReadAsync(Func<string, Task<string>> get, string id, JObject doc)
    {
        var slips = await new ErpNextListReader(get).ReadAsync("Salary Slip",
            "[\"name\",\"employee\",\"docstatus\",\"journal_entry\",\"gross_pay\",\"total_deduction\",\"net_pay\",\"payment_days\"]",
            ErpNextListReader.Filters(("payroll_entry", "=", id), ("docstatus", "!=", 2)));
        return FromRows(doc, slips);
    }

    public static PayrollSlipState FromRows(JObject doc, JArray slips)
    {
        var employees = (doc["employees"] as JArray ?? []).Select(row => row.Value<string>("employee"))
            .Where(name => !string.IsNullOrWhiteSpace(name)).ToHashSet();
        var submitted = slips.Count > 0 && slips.All(row => row.Value<int?>("docstatus") == 1);
        var journal = submitted ? slips.Select(row => row.Value<string>("journal_entry"))
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) : null;
        string? blocker = null;
        if (employees.Count == 0)
            blocker = slips.Count == 0
                ? "This payroll has no employees or active salary slips. Review the payroll entry in ERPNext before processing."
                : "This payroll has no employees. Review the linked salary slips in ERPNext.";
        else if (slips.Count == 0)
            blocker = "No active salary slips are linked to this payroll. Check salary slip creation in ERPNext.";
        else if (!employees.IsSubsetOf(slips.Select(row => row.Value<string>("employee"))))
            blocker = "Some employees are missing salary slips. Review the payroll in ERPNext.";
        else if (!submitted && (doc.Value<int?>("salary_slips_submitted") == 1 ||
                 slips.Any(row => row.Value<int?>("docstatus") != 0)))
            blocker = "Salary slip statuses are inconsistent. Refresh and review the slips in ERPNext.";
        else if (submitted && HasZeroNetPay(slips))
        {
            blocker = "Salary slips are submitted. Net pay is zero, so there is no bank payout.";
            if (journal == null)
                blocker += slips.All(s => s.Value<decimal?>("gross_pay") == 0m && s.Value<decimal?>("total_deduction") == 0m)
                    ? " Gross pay and deductions are both zero. No payroll Journal Entry is linked."
                    : " Review the missing payroll Journal Entry in ERPNext.";
            if (slips.All(s => s.Value<decimal?>("payment_days") == 0m))
                blocker += " Payment days are zero. Check attendance and payroll settings if this was unexpected.";
        }
        else if (submitted && journal == null)
            blocker = "Salary slips are submitted, but no payroll Journal Entry is linked. Check the accounting entries in ERPNext before payout. Do not resubmit the slips.";
        else if (submitted && string.IsNullOrWhiteSpace(doc.Value<string>("payment_account")))
            blocker = PaymentAccountRequired;
        return new(slips.Count > 0, submitted, journal, blocker);
    }
}
