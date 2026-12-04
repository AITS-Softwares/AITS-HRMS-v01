using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Razor.Compilation;

namespace Erp_Aits.Services;

public sealed record AppSearchPage(string Controller, string Action, string Title, string Section);

public sealed class AppSearchCatalog
{
    private readonly Lazy<IReadOnlyList<AppSearchPage>> _pages;

    public AppSearchCatalog(IActionDescriptorCollectionProvider actions, IWebHostEnvironment environment, ApplicationPartManager parts)
    {
        _pages = new(() =>
        {
            var views = new ViewsFeature();
            parts.PopulateFeature(views);
            var compiled = views.ViewDescriptors.Select(view => view.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return Build(actions.ActionDescriptors.Items.OfType<ControllerActionDescriptor>(),
                (controller, action) => compiled.Contains($"/Views/{controller}/{action}.cshtml")
                    || File.Exists(Path.Combine(environment.ContentRootPath, "Views", controller, action + ".cshtml")));
        });
    }

    public IReadOnlyList<AppSearchPage> Pages => _pages.Value;

    public static IReadOnlyList<AppSearchPage> Build(IEnumerable<ControllerActionDescriptor> actions,
        Func<string, string, bool> viewExists)
    {
        return actions.Where(action => action.ControllerName is not ("Account" or "Search")
                && !action.ActionName.Contains("Details", StringComparison.OrdinalIgnoreCase)
                && !new[] { "Delete", "Update", "Edit", "Sync", "Submit", "Cancel", "Get", "Search", "Export", "Download" }
                    .Any(prefix => action.ActionName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                && (action.ActionConstraints?.OfType<HttpMethodActionConstraint>().All(method => method.HttpMethods.Contains("GET")) ?? true)
                && (action.ControllerName == "Home" && action.ActionName == "Index" || viewExists(action.ControllerName, action.ActionName)))
            .Select(action => new AppSearchPage(action.ControllerName, action.ActionName,
                action.ControllerName == "Home" && action.ActionName == "Index" ? "Dashboard"
                    : Words(action.ActionName == "Index" ? action.ControllerName : action.ActionName),
                action.ControllerName == "HR" ? "HRMS" : Words(action.ControllerName)))
            .DistinctBy(page => (page.Controller, page.Action))
            .OrderBy(page => page.Title).ToList();
    }

    private static string Words(string value) => Regex.Replace(
        Regex.Replace(value, "([A-Z]+)([A-Z][a-z])", "$1 $2"), "([a-z0-9])([A-Z])", "$1 $2")
        .Replace("Create ", "New ").Replace("Api ", "API ");
}
