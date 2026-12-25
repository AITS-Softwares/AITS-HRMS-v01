using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers;

public partial class HRController
{
    private async Task EnsurePayrollPaymentUpdateAllowedAsync(string id, JObject doc)
    {
        var access = await HttpContext.RequestServices.GetRequiredService<PayrollEntryPermissions>().GetAsync(HttpContext);
        if (!access.CanEdit || doc.Value<int?>("docstatus") != 1 ||
            access.Company != null && doc.Value<string>("company") != access.Company)
            throw new InvalidOperationException("You cannot update payment details for this payroll.");
        await EnsureWorkflowActionAllowedAsync("Payroll Entry", id, "process");
        var rights = JObject.Parse(await _erpNextService.GetAsync(
            "/api/method/frappe.client.get_doc_permissions?doctype=Payroll%20Entry&docname=" + Uri.EscapeDataString(id)))["message"]?["permissions"];
        if (rights?.Value<int?>("write") != 1)
            throw new InvalidOperationException("ERPNext does not allow payment updates for this account.");
        var meta = JObject.Parse(await _erpNextService.GetAsync("/api/resource/DocType/Payroll%20Entry"))["data"];
        if (!(meta?["fields"] as JArray ?? []).Any(f => f.Value<string>("fieldname") == "payment_account" && f.Value<int?>("allow_on_submit") == 1))
            throw new InvalidOperationException("ERPNext does not allow Payment Account updates after submission.");
    }

    [HttpPost("HR/PayrollEntryPaymentAccount/{id}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult> UpdatePayrollPaymentAccount(string id, string paymentAccount, string modified)
    {
        try
        {
            var path = "/api/resource/Payroll%20Entry/" + Uri.EscapeDataString(id);
            var doc = JObject.Parse(await _erpNextService.GetAsync(path))["data"] as JObject
                ?? throw new InvalidOperationException("Payroll Entry was not found.");
            await EnsurePayrollPaymentUpdateAllowedAsync(id, doc);
            if (string.IsNullOrWhiteSpace(modified) || doc.Value<string>("modified") != modified)
                throw new InvalidOperationException("Payroll changed. Refresh before updating the Payment Account.");
            if (string.IsNullOrWhiteSpace(paymentAccount))
                throw new InvalidOperationException("Select a Payment Account.");
            var account = JObject.Parse(await _erpNextService.GetAsync("/api/resource/Account/" + Uri.EscapeDataString(paymentAccount)))["data"];
            if (account?.Value<string>("company") != doc.Value<string>("company") ||
                account.Value<int?>("is_group") != 0 || account.Value<int?>("disabled") == 1 ||
                account.Value<string>("account_type") is not ("Bank" or "Cash"))
                throw new InvalidOperationException("Select an active bank or cash account for this payroll's company.");
            await _erpNextService.PutAsync(path, new JObject { ["payment_account"] = paymentAccount, ["modified"] = modified });
            var saved = JObject.Parse(await _erpNextService.GetAsync(path))["data"];
            if (saved?.Value<string>("payment_account") != paymentAccount)
                throw new InvalidOperationException("Payment Account update could not be confirmed. Refresh before retrying.");
            TempData["Success"] = "Payment Account updated.";
        }
        catch (InvalidOperationException ex) { TempData["ErpNextError"] = ex.Message; }
        catch (Exception) { TempData["ErpNextError"] = "Payment Account update could not be confirmed. Refresh before retrying."; }
        return RedirectToAction(nameof(PayrollEntryDetails), new { id });
    }
}
