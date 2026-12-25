using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;

namespace Erp_Aits.Controllers;

public partial class HRController
{
    private Task<PayrollEntryAccess> SalarySlipAccessAsync() =>
        HttpContext.RequestServices.GetRequiredService<PayrollEntryPermissions>().GetAsync(HttpContext, salarySlip: true);

    private SalarySlipActions SlipActions() => new(_erpNextService.GetAsync, _erpNextService.PostMethodAsync,
        _erpNextService.PutAsync, _erpNextService.DeleteAsync);

    [HttpPost("HR/SalarySlipDetails")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult> ChangeSalarySlip(string id, string operation, string modified, string? returnUrl)
    {
        var access = await SalarySlipAccessAsync();
        if (!access.CanView || string.IsNullOrWhiteSpace(id)) return StatusCode(403);
        try
        {
            var target = await SlipActions().ExecuteAsync(id, operation, modified, access, await Request.ReadFormAsync());
            TempData["Success"] = operation switch
            {
                "save" => "Salary slip saved as Draft.",
                "submit" => "Salary slip submitted.",
                "cancel" => "Salary slip cancelled.",
                "amend" => "Amended salary slip created as Draft.",
                _ => "Salary slip deleted."
            };
            if (target == null) return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(SalarySlip));
            id = target;
        }
        catch (InvalidOperationException ex) { TempData["ErpNextError"] = ex.Message; }
        catch (ErpNextMethodException ex) when (ex.StatusCode is 400 or 403 or 409 or 417 or 422)
        { TempData["ErpNextError"] = ex.WorkflowMessage(); }
        catch (Exception) { TempData["ErpNextError"] = "Could not confirm the salary slip action. Check its status in ERPNext before retrying."; }
        return RedirectToAction(nameof(SalarySlipDetails), new { id, returnUrl });
    }
}
