using Erp_Aits.Models;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ErpNextPayrollOverview(Func<string, Task<string>> get)
{
    public async Task<PayrollDraftCounts> ReadDraftsAsync()
    {
        var dashboard = new ErpNextDashboardData(get);
        async Task<int?> CountDrafts(string doctype)
        {
            try
            {
                return await dashboard.CountAsync(doctype, ErpNextListReader.Filters(("docstatus", "=", 0)));
            }
            catch { return null; }
        }

        var entries = CountDrafts("Payroll Entry");
        var slips = CountDrafts("Salary Slip");
        await Task.WhenAll(entries, slips);
        return new PayrollDraftCounts(await entries, await slips);
    }

    public async Task<PayrollOverviewCounts> ReadAsync()
    {
        var reader = new ErpNextListReader(get);
        async Task<JArray?> Read(string doctype)
        {
            try { return await reader.ReadAsync(doctype, "[\"name\",\"docstatus\"]"); }
            catch { return null; }
        }
        var slips = Read("Salary Slip");
        var entries = Read("Payroll Entry");
        await Task.WhenAll(slips, entries);
        var payrollEntries = await entries;
        return new PayrollOverviewCounts
        {
            SalarySlips = (await slips)?.Count,
            PayrollEntries = payrollEntries?.Count,
            DraftPayrollEntries = payrollEntries?.Count(row => row.Value<int?>("docstatus") == 0)
        };
    }
}
