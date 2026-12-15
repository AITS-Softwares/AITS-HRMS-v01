using System.Collections;
using Erp_Aits.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ErpConnectionsResultFilter(ErpConnectionsCatalog catalog, IDataProtectionProvider protection) : IAsyncResultFilter
{
    private readonly IDataProtector _protector = protection.CreateProtector("HRMS.Connections.Context.v1");
    public static string SessionKey(HttpContext context) => context.Session.Id + ":" + context.Session.GetString("CompanyId") + ":" + context.Session.GetString("UserId");
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (HttpMethods.IsGet(context.HttpContext.Request.Method) && context.Result is ViewResult view
            && context.ActionDescriptor is ControllerActionDescriptor action
            && context.HttpContext.Session.GetString("CompanyId") != null
            && !action.ActionName.StartsWith("Create") && !action.ActionName.StartsWith("New"))
        {
            var model = view.Model;
            var definition = model == null || model is IEnumerable && model is not JObject ? null : catalog.Find(model.GetType().Name);
            var name = model?.GetType().GetProperty("ErpNextId")?.GetValue(model)?.ToString();
            if (definition == null && model is JObject json)
            { definition = catalog.Find(json.Value<string>("doctype") ?? ""); name = json.Value<string>("name"); }
            var recordRoute = context.RouteData.Values["id"] != null || !string.IsNullOrWhiteSpace(context.HttpContext.Request.Query["id"]);
            if (definition == null && action.ControllerName == "HR" && (action.ActionName.Contains("Details") || recordRoute))
            {
                definition = catalog.Find(action.ActionName.Replace("Details", ""));
                var doc = view.ViewData.Values.OfType<JObject>().FirstOrDefault(d => d.Value<string>("doctype") == definition?.Doctype);
                if (doc != null) name = doc.Value<string>("name");
            }
            if (string.IsNullOrWhiteSpace(name) && definition != null && (action.ActionName.Contains("Details") || action.ActionName.StartsWith("Edit") || recordRoute))
                name = model?.GetType().GetProperty("Name")?.GetValue(model)?.ToString();
            if (definition != null && !string.IsNullOrWhiteSpace(name) && catalog.Page(definition.Doctype) != null)
            {
                var company = context.HttpContext.GetCompanyContext();
                if (company?.HasVerifiedErpMapping != true)
                {
                    await next();
                    return;
                }
                var target = new ErpConnectionsContext(definition.Doctype, name, action.ControllerName, action.ActionName,
                    SessionKey(context.HttpContext), DateTime.UtcNow.AddHours(2), company.CompanyId,
                    company.AuthorizationRevision, company.ConfigurationRevision, company.ErpNextCompany!);
                view.ViewData["ErpConnectionsTarget"] = new ErpConnectionsTarget(_protector.Protect(JsonConvert.SerializeObject(target)), definition.Doctype, name, definition.BaselineConnections);
            }
        }
        await next();
    }
}
