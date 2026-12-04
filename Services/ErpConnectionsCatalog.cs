using System.Text.Json;
using System.Text.RegularExpressions;
using Erp_Aits.Models;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Razor.Compilation;

namespace Erp_Aits.Services;

public sealed class ErpConnectionsCatalog
{
    public IReadOnlyList<ErpConnectionsDefinition> Definitions { get; }
    private readonly IActionDescriptorCollectionProvider _actions;
    private readonly IWebHostEnvironment _environment;
    private readonly HashSet<string> _compiledViews;
    private readonly Dictionary<string, string[]> _viewMappings;
    public ErpConnectionsCatalog(IActionDescriptorCollectionProvider actions, IWebHostEnvironment environment, ApplicationPartManager parts)
    {
        _actions = actions; _environment = environment;
        Definitions = JsonSerializer.Deserialize<List<ErpConnectionsDefinition>>(
            File.ReadAllText(Path.Combine(environment.ContentRootPath, "Infrastructure", "ErpNext", "ConnectionsCatalog.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        _viewMappings = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(
            Path.Combine(environment.ContentRootPath, "Infrastructure", "ErpNext", "ConnectionPageViews.json"))) ?? new Dictionary<string, string[]>();
        var feature = new ViewsFeature(); parts.PopulateFeature(feature);
        _compiledViews = feature.ViewDescriptors.Select(v => v.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
    public static string Normalize(string value) => Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]", "");
    public ErpConnectionsDefinition? Find(string alias) => Definitions.FirstOrDefault(d => Normalize(d.Doctype) == Normalize(alias) || d.Aliases.Contains(Normalize(alias)));
    public ErpConnectionPage? Page(string doctype)
    {
        var definition = Find(doctype);
        if (definition == null) return null;
        var aliases = definition.Aliases.Append(Normalize(definition.Doctype)).ToArray();
        var actions = _actions.ActionDescriptors.Items.OfType<ControllerActionDescriptor>()
            .Where(a => a.ControllerName != "Connections" && (a.ActionConstraints?.OfType<HttpMethodActionConstraint>()
                .All(c => c.HttpMethods.Contains("GET")) ?? true)).ToArray();
        bool Matches(string name) => aliases.Contains(Normalize(name));
        bool Exists(string path) => _compiledViews.Contains(path) || File.Exists(Path.Combine(_environment.ContentRootPath, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        bool HasView(ControllerActionDescriptor a) => Exists($"/Views/{a.ControllerName}/{a.ActionName}.cshtml")
            || _viewMappings.TryGetValue(a.ControllerName + "/" + a.ActionName, out var views) && views.Any(Exists);
        var list = actions.Where(HasView).Where(a => Matches(a.ActionName) || Matches(a.ActionName.TrimEnd('s'))
                || a.ActionName.EndsWith("List") && Matches(a.ActionName[..^4]))
            .OrderBy(a => a.ActionName.EndsWith("List") ? 0 : Matches(a.ActionName) ? 1 : 2).FirstOrDefault();
        if (list == null) return null;
        var details = actions.FirstOrDefault(a => a.ControllerName == list.ControllerName && a.ActionName.EndsWith("Details") && Matches(a.ActionName[..^7]));
        var parameter = details?.Parameters.FirstOrDefault(p => p.Name.Equals("id", StringComparison.OrdinalIgnoreCase) || p.Name.Equals("name", StringComparison.OrdinalIgnoreCase));
        var create = actions.FirstOrDefault(a => a.ControllerName == list.ControllerName && HasView(a)
            && (a.ActionName.StartsWith("Create") && Matches(a.ActionName[6..]) || a.ActionName.StartsWith("New") && Matches(a.ActionName[3..])));
        create ??= actions.FirstOrDefault(a => a.ControllerName == "HR" && a.ActionName ==
            (doctype == "Leave Application" ? "CreateLeave" : doctype == "Payroll Entry" ? "CreatePayrollEntry" : ""));
        return new(definition, list.ControllerName, list.ActionName, parameter == null ? null : details!.ActionName,
            parameter?.Name, parameter?.ParameterType == typeof(int) || parameter?.ParameterType == typeof(int?), create?.ActionName,
            list.Parameters.Where(p => p.ParameterType == typeof(string)).Select(p => p.Name).ToArray());
    }
}
