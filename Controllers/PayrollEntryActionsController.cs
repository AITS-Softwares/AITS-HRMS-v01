using System.Text;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Erp_Aits.Infrastructure.ErpNext;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers;

public sealed class PayrollEntryActionsController(ErpNextService erpNext, PayrollEntryPermissions permissions,
    ErpNextApprovalWorkflows workflows, WorkflowAppAccess workflowAccess,
    ErpNextConnectionResolver connectionResolver) : Controller
{
    [HttpPost("/HR/PayrollEntryActions")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Execute(string action, string[] ids, string? value, string? field)
    {
        if (HttpContext.Session.GetString("UserId") == null && HttpContext.Session.GetString("CompanyId") == null)
            return RedirectToAction("Login", "Account");
        var access = await permissions.GetAsync(HttpContext);
        if (!access.CanView) return StatusCode(403, "You do not have permission to view payroll entries.");
        if (!PayrollEntryActionsService.Actions.Contains(action)) return BadRequest("Unsupported payroll action.");
        if (action == "export" ? !access.CanView : action == "delete" ? !access.CanDelete : !access.CanEdit)
            return StatusCode(403, "You do not have permission for this payroll action.");
        string[] selected;
        try { selected = PayrollEntryActionsService.ValidateSelection(ids); }
        catch (InvalidOperationException ex) { TempData["ErpNextError"] = ex.Message; return RedirectToAction("PayrollEntry", "HR"); }
        var service = new PayrollEntryActionsService(
            erpNext.GetAsync, erpNext.PostMethodAsync, erpNext.DeleteAsync,
            connectionResolver.Resolve().TenantScope);
        if (action == "export")
        {
            try
            {
                var csv = new StringBuilder("ID,Status,Company,Currency,Start Date,End Date,Employees\r\n");
                foreach (var id in selected)
                {
                    var doc = await service.LoadAsync(id, access.Company);
                    csv.AppendLine(string.Join(",", new[] { "name", "status", "company", "currency", "start_date", "end_date", "number_of_employees" }
                        .Select(field => CsvCell(doc[field]?.ToString() ?? ""))));
                }
                return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(),
                    "text/csv", "payroll-entries.csv");
            }
            catch { TempData["ErpNextError"] = "Export failed. Check selected entries and permissions in ERPNext."; return RedirectToAction("PayrollEntry", "HR"); }
        }
        var results = new List<PayrollEntryActionResult>();
        foreach (var id in selected)
        {
            try
            {
                if (action is "submit" or "cancel" or "delete" or "edit" or "payout")
                {
                    if (await workflows.WorkflowAsync("Payroll Entry") != null)
                        await workflows.GuardAsync("Payroll Entry", id, action == "payout" ? "process" : action,
                            await workflowAccess.GetAsync(HttpContext));
                }
                results.Add(await service.ExecuteAsync(id, action, value, access.Company, field));
            }
            catch (InvalidOperationException ex) { results.Add(new(id, false, ex.Message)); }
            catch { results.Add(new(id, false, "Approval status could not be checked. Refresh the record before retrying.")); }
        }
        var batchId = Guid.NewGuid().ToString("N");
        // Redirect after POST so refreshing a results page cannot repeat a payout or cancellation.
        var old = HttpContext.Session.GetString("PayrollEntryActions.LastBatch");
        if (old != null) HttpContext.Session.Remove("PayrollEntryActions." + old);
        HttpContext.Session.SetString("PayrollEntryActions.LastBatch", batchId);
        HttpContext.Session.SetString("PayrollEntryActions." + batchId, JsonConvert.SerializeObject(new PayrollEntryActionBatch(action, results)));
        return RedirectToAction(nameof(Results), new { batchId });
    }

    [HttpGet("/HR/PayrollEntryActionResults/{batchId}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Results(string batchId)
    {
        if (HttpContext.Session.GetString("UserId") == null && HttpContext.Session.GetString("CompanyId") == null)
            return RedirectToAction("Login", "Account");
        if (!Guid.TryParseExact(batchId, "N", out _)) return NotFound();
        var json = HttpContext.Session.GetString("PayrollEntryActions." + batchId);
        if (json == null) return RedirectToAction("PayrollEntry", "HR");
        return View("~/Views/HR/PayrollEntryActionResults.cshtml", JsonConvert.DeserializeObject<PayrollEntryActionBatch>(json));
    }

    [NonAction]
    public static string CsvCell(string value)
    {
        if (value.TrimStart().StartsWith('=') || value.TrimStart().StartsWith('+') || value.TrimStart().StartsWith('-') || value.TrimStart().StartsWith('@')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
