using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Rendering;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class MappedCompanyOptionsFilter : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var tenant = context.HttpContext.GetCompanyContext();
        if (context.Result is ViewResult view && tenant?.HasVerifiedErpMapping == true &&
            string.Equals(context.RouteData.Values["controller"]?.ToString(), "HR", StringComparison.OrdinalIgnoreCase))
        {
            var company = tenant.ErpNextCompany!.Trim();
            foreach (var key in new[] { "Companies", "CompanyList", "CompanyOptions" })
            {
                var options = view.ViewData[key];
                view.ViewData[key] = Restrict(options, company);
            }
        }
        await next();
    }

    public static object? Restrict(object? options, string company) => options switch
    {
        List<string> => new List<string> { company },
        JArray => new JArray(new JObject { ["name"] = company, ["company_name"] = company }),
        IEnumerable<SelectListItem> => new List<SelectListItem> { new(company, company) },
        List<object> => new List<object> { new { name = company, company_name = company } },
        _ => options
    };
}
