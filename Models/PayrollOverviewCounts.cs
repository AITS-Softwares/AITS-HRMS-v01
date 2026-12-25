namespace Erp_Aits.Models;

public sealed record PayrollDraftCounts(int? PayrollEntries, int? SalarySlips);

public sealed class PayrollOverviewCounts
{
    public int? SalarySlips { get; set; }
    public int? PayrollEntries { get; set; }
    public int? DraftPayrollEntries { get; set; }
    public bool HasFailures => !SalarySlips.HasValue || !PayrollEntries.HasValue;
}
