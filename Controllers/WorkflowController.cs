using Erp_Aits.Models;
using Erp_Aits.Services;
using Erp_Aits.Infrastructure.ErpNext;
using Microsoft.AspNetCore.Mvc;

namespace Erp_Aits.Controllers;

public sealed class WorkflowController(ErpNextApprovalWorkflows workflows, WorkflowAppAccess access,
    PayrollEntryPermissions payrollPermissions, ILogger<WorkflowController> logger) : Controller
{
    [HttpGet, ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Panel(string module, string id)
    {
        try
        {
            var actor = await access.GetAsync(HttpContext);
            if (module == "Payroll Entry" && !(await payrollPermissions.GetAsync(HttpContext)).CanView) return StatusCode(403);
            return Json(await workflows.PanelAsync(module, id, actor));
        }
        catch (ErpNextMethodException ex) when (ex.StatusCode is 401 or 403)
        { return StatusCode(403, new { message = ex.WorkflowMessage() }); }
        catch (ErpNextApiException ex)
        {
            logger.LogWarning(ex, "ERPNext rejected workflow panel request for {Module}/{Id}", module, id);
            return UnprocessableEntity(new
            {
                message = ex.Message,
                title = ex.Title,
                exceptionType = ex.ExceptionType,
                erpNextStatusCode = ex.StatusCode.HasValue ? (int?)ex.StatusCode.Value : null
            });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = FriendlyErpNextError(ex.Message) }); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not load approval panel for {Module}/{Id}", module, id); return StatusCode(502, new { message = "Approval status could not load. Check the ERPNext connection and workflow permissions, then refresh." }); }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Apply(string module, string id, string action, string modified, string? note, string[]? selectedEmployees)
    {
        try
        {
            var actor = await access.GetAsync(HttpContext);
            if (module == "Payroll Entry" && !(await payrollPermissions.GetAsync(HttpContext)).CanEdit) return StatusCode(403);
            var warning = await workflows.ApplyAsync(module, id, action, modified, note, actor, selectedEmployees);
            return Json(new { success = true, warning });
        }
        catch (ErpNextMethodException ex) when (ex.StatusCode is 400 or 401 or 403 or 409 or 417 or 422)
        { return BadRequest(new { message = ex.WorkflowMessage(), rejected = true }); }
        catch (ErpNextApiException ex)
        {
            logger.LogWarning(ex, "ERPNext rejected workflow action for {Module}/{Id}", module, id);
            return StatusCode(ex.StatusCode.HasValue ? 422 : 502, new
            {
                message = ex.Message,
                title = ex.Title,
                exceptionType = ex.ExceptionType,
                erpNextStatusCode = ex.StatusCode.HasValue ? (int?)ex.StatusCode.Value : null
            });
        }
        catch (InvalidOperationException ex) { return BadRequest(new { message = FriendlyErpNextError(ex.Message) }); }
        catch (Exception ex)
        {
            logger.LogError(ex, "ERPNext workflow action failed for {Module}/{Id}", module, id);
            return StatusCode(502, new { message = "ERPNext rejected or could not confirm the action: " + FriendlyErpNextError(ex.Message) });
        }
    }

    private static string FriendlyErpNextError(string raw) => ErpNextErrorFormatter.Parse(raw).DisplayMessage;
}
