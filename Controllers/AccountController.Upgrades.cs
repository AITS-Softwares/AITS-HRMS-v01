using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace Erp_Aits.Controllers;

public partial class AccountController
{
    private async Task<int?> UpgradeCompany()
    {
        var context=HttpContext.GetCompanyContext();
        if(context is null)return null;
        await using var accessConnection=new SqlConnection(GetConnectionString());
        await accessConnection.OpenAsync(HttpContext.RequestAborted);
        await using var accessCommand=new SqlCommand("SELECT COALESCE(TrialUserLimit,3),PaidUserLimit,PaidPlanName FROM dbo.CompanyTrials WHERE CompanyId=@Company",accessConnection);
        accessCommand.Parameters.AddWithValue("@Company",context.CompanyId);
        await using var accessReader=await accessCommand.ExecuteReaderAsync(HttpContext.RequestAborted);
        if(!await accessReader.ReadAsync(HttpContext.RequestAborted))return null;
        var access=CompanyTrialAccess.From(context,accessReader.GetInt32(0),
            accessReader.IsDBNull(1)?null:accessReader.GetInt32(1),accessReader.IsDBNull(2)?null:accessReader.GetString(2));
        ViewData["CompanyWorkspaceName"]=access.CompanyName;
        ViewData["UpgradeAccess"]=access;
        var companyId=context.CompanyId;
        if(HttpContext.Session.GetString("LoginType")=="Company")return companyId;
        if(!int.TryParse(HttpContext.Session.GetString("UserId"),out var userId))return null;
        using var connection=new SqlConnection(GetConnectionString());connection.Open();
        using var command=new SqlCommand("SELECT COUNT(*) FROM dbo.Users WHERE Id=@User AND CompanyId=@Company AND Role='Admin' AND IsActive=1 AND IsDeleted=0",connection);
        command.Parameters.AddWithValue("@User",userId);command.Parameters.AddWithValue("@Company",companyId);
        return Convert.ToInt32(command.ExecuteScalar())==1?companyId:null;
    }

    [HttpGet]
    public async Task<IActionResult> Upgrade()
    {
        var companyId=await UpgradeCompany();
        if(companyId is null)return RedirectToAction(nameof(AccessDenied));
        var store=HttpContext.RequestServices.GetRequiredService<PlatformAdminStore>();
        return View(new CompanyUpgradePage(store.Settings(),store.Requests(companyId)));
    }

    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> Upgrade(UpgradeRequestInput input)
    {
        var companyId=await UpgradeCompany();
        if(companyId is null)return RedirectToAction(nameof(AccessDenied));
        var store=HttpContext.RequestServices.GetRequiredService<PlatformAdminStore>();
        if(!ModelState.IsValid)return View(new CompanyUpgradePage(store.Settings(),store.Requests(companyId)));
        try
        {
            var actor=HttpContext.Session.GetString("LoginType")=="Company"
                ? HttpContext.Session.GetString("Email")! : HttpContext.Session.GetString("UserEmail")!;
            var id=store.SubmitRequest(companyId.Value,actor,input);
            // Save the inbox message before attempting delivery. Email failure never loses the request.
            try
            {
                var request=store.Requests(companyId).Single(r=>r.Id==id);
                var notifier=HttpContext.RequestServices.GetRequiredService<IUpgradeRequestNotifier>();
                store.SetEmailState(id,notifier.Send(request,store.Settings()));
            }
            catch(Exception ex)
            {
                _logger.LogError(ex,"Upgrade request {RequestId} saved but notification could not be sent",id);
                try { store.SetEmailState(id,"Failed","Notification delivery failed; retry from the upgrade inbox."); }
                catch(SqlException stateException) { _logger.LogError(stateException,"Could not update upgrade notification status"); }
            }
            TempData["UpgradeSuccess"]="Your upgrade request has been sent to the super admin. Your current plan stays unchanged until activation.";
            return RedirectToAction(nameof(Upgrade));
        }
        catch(InvalidOperationException ex){ModelState.AddModelError("",ex.Message);}
        catch(SqlException ex){_logger.LogError(ex,"Could not save company upgrade request");ModelState.AddModelError("","We could not save your request. Please try again.");}
        return View(new CompanyUpgradePage(store.Settings(),store.Requests(companyId)));
    }
}




