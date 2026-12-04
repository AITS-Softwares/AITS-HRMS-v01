using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;

namespace Erp_Aits.Controllers;

public sealed class SearchController : Controller
{
    private readonly AppSearchCatalog _catalog;
    private readonly IPageAccessService _access;

    public SearchController(AppSearchCatalog catalog, IPageAccessService access)
    {
        _catalog = catalog;
        _access = access;
    }

    [HttpGet("/Search/Pages")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Pages()
    {
        var userId = HttpContext.Session.GetString("UserId");
        var companyId = HttpContext.Session.GetString("CompanyId");
        if (string.IsNullOrWhiteSpace(userId) && string.IsNullOrWhiteSpace(companyId)) return Unauthorized();

        var role = HttpContext.Session.GetString("UserRole") ?? "User";
        var loginType = HttpContext.Session.GetString("LoginType") ?? "User";
        var fullAccess = string.Equals(loginType, "Company", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "Company Admin", StringComparison.OrdinalIgnoreCase);
        var permitted = new HashSet<(string, string)>();
        if (!fullAccess && int.TryParse(userId, out var id))
        {
            foreach (var page in await _access.GetUserPermissionsList(id, loginType, role))
                permitted.Add((page.ControllerName, page.ActionName));
        }

        // HR pages and API Config are already available to signed-in users in
        // the existing navigation. Other pages retain their permission checks.
        var pages = _catalog.Pages.Where(page => fullAccess || page.Controller is "HR" or "Home" or "ApiConfiguration"
            || permitted.Contains((page.Controller, page.Action)))
            .Select(page => new { title = page.Title, section = page.Section,
                url = Url.Action(page.Action, page.Controller) })
            .Where(page => page.url != null);
        return Json(pages);
    }
}
