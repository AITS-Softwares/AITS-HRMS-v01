using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public static class SalarySlipAccountingValidator
{
    public static string? FindIssue(JObject slip)
    {
        var grossPay = slip.Value<decimal?>("gross_pay") ?? 0;
        var totalDeduction = slip.Value<decimal?>("total_deduction") ?? 0;
        var earnings = slip["earnings"] as JArray ?? [];
        var deductions = slip["deductions"] as JArray ?? [];
        var hasAccountingAmount = earnings.Concat(deductions)
            .Any(row => Math.Abs(row.Value<decimal?>("amount") ?? 0) > 0.000001m);
        if (Math.Abs(grossPay) > 0.000001m || Math.Abs(totalDeduction) > 0.000001m || hasAccountingAmount)
            return null;

        var employee = slip.Value<string>("employee") ?? "the employee";
        var structure = slip.Value<string>("salary_structure") ?? "the assigned Salary Structure";
        var paymentDays = slip.Value<decimal?>("payment_days") ?? 0;
        var absentDays = slip.Value<decimal?>("absent_days") ?? 0;
        if (paymentDays <= 0)
            return $"Salary Slip for {employee} has zero payment days, {absentDays:0.##} absent days, and no non-zero earnings or deductions. Check attendance for the payroll dates and the components/base amounts in Salary Structure {structure}, then regenerate the slip.";
        return $"Salary Slip for {employee} has no non-zero earnings or deductions. Add valid earning/deduction components and amounts to Salary Structure {structure}, then regenerate the slip.";
    }
}
