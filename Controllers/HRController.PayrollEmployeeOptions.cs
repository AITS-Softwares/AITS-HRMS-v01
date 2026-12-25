using Microsoft.AspNetCore.Mvc;
using Erp_Aits.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers;

public partial class HRController
{
    [HttpGet("HR/PayrollEmployeeOptions")]
    public async Task<IActionResult> PayrollEmployeeOptions(SalaryRegister model)
    {
        if (HttpContext.Session.GetString("UserId") == null && HttpContext.Session.GetString("CompanyId") == null)
            return Unauthorized();
        if (string.IsNullOrWhiteSpace(model.Company) || model.StartDate == default || model.EndDate < model.StartDate ||
            string.IsNullOrWhiteSpace(model.PayrollFrequency))
            return BadRequest(new { message = "Select company, payroll frequency and valid payroll dates first." });
        var filters = new JObject {
            ["company"] = model.Company, ["currency"] = model.Currency,
            ["payroll_frequency"] = model.PayrollFrequency, ["payroll_payable_account"] = model.PayrollPayableAccount,
            ["salary_slip_based_on_timesheet"] = model.SalarySlipBasedOnTimesheet ? 1 : 0,
            ["start_date"] = model.StartDate.ToString("yyyy-MM-dd"), ["end_date"] = model.EndDate.ToString("yyyy-MM-dd")
        };
        foreach (var pair in new[] { ("branch",model.Branch), ("department",model.Department), ("designation",model.Designation), ("grade",model.Grade) })
            if (!string.IsNullOrWhiteSpace(pair.Item2)) filters[pair.Item1] = pair.Item2;
        try
        {
            var url = "/api/method/frappe.desk.search.search_link?doctype=Employee&txt=&query=hrms.payroll.doctype.payroll_entry.payroll_entry.employee_query&reference_doctype=Payroll%20Entry&page_length=10000&filters="
                + Uri.EscapeDataString(filters.ToString(Formatting.None));
            var rows = JObject.Parse(await _erpNextService.GetAsync(url))["message"] as JArray
                ?? throw new InvalidOperationException("ERPNext did not return employee choices.");
            return Json(new { ids = rows.Select(row => row.Value<string>("value")).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToArray() });
        }
        catch (Exception) { return StatusCode(502, new { message = "ERPNext employee eligibility could not load. Please try again." }); }
    }
}
