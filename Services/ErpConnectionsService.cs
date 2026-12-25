using Erp_Aits.Infrastructure.ErpNext;
using Erp_Aits.Models;
using Microsoft.AspNetCore.DataProtection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ErpConnectionsService(ErpNextService erp, ErpConnectionsCatalog catalog, ErpNextReadCache cache,
    ErpNextConnectionResolver resolver, IDataProtectionProvider protection, WorkflowAppAccess access,
    IPageAccessService pages)
{
    private readonly IDataProtector _protector = protection.CreateProtector("HRMS.Connections.Context.v1");
    private string? _scope;
    private string Scope
    {
        get
        {
            if (_scope != null) return _scope;
            var connection = resolver.Resolve();
            _scope = "connections:" + connection.TenantScope;
            return _scope;
        }
    }
    private async Task<string> ReadAsync(string scope, string url, int seconds = 60) => await cache.ReadAsync(scope, url, () => erp.GetAsync(url), TimeSpan.FromSeconds(seconds));
    public async Task<JObject> MetadataAsync(string type)
    {
        if (catalog.Find(type) == null) throw new InvalidOperationException("This document type has no supported app page.");
        var url = "/api/method/frappe.desk.form.load.getdoctype?doctype=" + Uri.EscapeDataString(type);
        var response = JObject.Parse(await ReadAsync(Scope + ":metadata", url, 900));
        return (response["docs"] as JArray)?.OfType<JObject>().FirstOrDefault(d => d.Value<string>("name") == type)
            ?? throw new InvalidOperationException("ERPNext did not return the form's connection metadata.");
    }
    private async Task<bool> AllowedAsync(HttpContext context, ErpConnectionPage page, WorkflowActor actor) => actor.IsAdmin
        || int.TryParse(context.Session.GetString("UserId"), out var id) && await pages.HasAccess(id, page.Controller, page.ListAction);
    public async Task<(ErpConnectionsContext Context, JObject Document, WorkflowActor Actor)> AuthorizeAsync(HttpContext http, string token)
    {
        ErpConnectionsContext target;
        try { target = JsonConvert.DeserializeObject<ErpConnectionsContext>(_protector.Unprotect(token))!; }
        catch { throw new InvalidOperationException("This Connections link has expired. Reload the record."); }
        var company = http.GetCompanyContext();
        if (target == null || company == null || target.ExpiresUtc < DateTime.UtcNow ||
            target.Session != ErpConnectionsResultFilter.SessionKey(http) ||
            target.CompanyId != company.CompanyId ||
            target.AuthorizationRevision != company.AuthorizationRevision ||
            target.ConfigurationRevision != company.ConfigurationRevision ||
            !string.Equals(target.ErpNextCompany, company.ErpNextCompany, StringComparison.Ordinal))
            throw new InvalidOperationException("This Connections link has expired. Reload the record.");
        var actor = await access.GetAsync(http);
        var doc = JObject.Parse(await erp.GetAsync("/api/resource/" + Uri.EscapeDataString(target.Doctype) + "/" + Uri.EscapeDataString(target.Name)))["data"] as JObject
            ?? throw new InvalidOperationException("The source record is unavailable in ERPNext.");
        var page = catalog.Page(target.Doctype) ?? throw new InvalidOperationException("This record has no supported app page.");
        var own = !string.IsNullOrWhiteSpace(actor.Employee) && (target.Doctype == "Employee" ? target.Name : doc.Value<string>("employee")) == actor.Employee;
        if (!own && !await AllowedAsync(http, page, actor)) throw new InvalidOperationException("You cannot view this record's connections.");
        return (target, doc, actor);
    }
    private static JObject Dashboard(JObject meta) => meta["__dashboard"] as JObject
        ?? (meta["__dashboard"]?.Type == JTokenType.String ? JObject.Parse(meta["__dashboard"]!.ToString()) : new JObject());
    private async Task<List<(string Label, ErpConnectionPage[] Pages)>> GroupsAsync(HttpContext http, JObject meta, WorkflowActor actor)
    {
        var groups = new List<(string, ErpConnectionPage[])>();
        foreach (var group in Dashboard(meta)["transactions"] as JArray ?? [])
        {
            var items = new List<ErpConnectionPage>();
            foreach (var item in group["items"] as JArray ?? [])
            {
                var type = item.Type == JTokenType.String ? item.ToString() : item.Value<string>("doctype") ?? "";
                var page = catalog.Page(type);
                if (page != null && await AllowedAsync(http, page, actor)) items.Add(page);
            }
            if (items.Count > 0) groups.Add((group.Value<string>("label") ?? "Related Records", items.ToArray()));
        }
        return groups;
    }
    public async Task<object> LoadAsync(HttpContext http, string token, bool refresh, bool discover = false)
    {
        var source = await AuthorizeAsync(http, token);
        var meta = await MetadataAsync(source.Context.Doctype);
        var groups = await GroupsAsync(http, meta, source.Actor);
        if (discover) return new { applicable = groups.Count > 0 };
        var scope = Scope + ":" + source.Context.Session + ":" + source.Context.Doctype + ":" + source.Context.Name;
        if (refresh) { cache.Invalidate(scope); cache.Invalidate(Scope + ":" + source.Context.Session + ":records"); }
        var items = groups.SelectMany(g => g.Pages).Select(p => p.Definition.Doctype).Distinct().ToArray();
        JObject counts = new(); string? warning = null;
        if (items.Length > 0)
        {
            try
            {
                var url = "/api/method/frappe.desk.notifications.get_open_count?doctype=" + Uri.EscapeDataString(source.Context.Doctype)
                    + "&name=" + Uri.EscapeDataString(source.Context.Name) + "&items=" + Uri.EscapeDataString(JsonConvert.SerializeObject(items));
                counts = JObject.Parse(await ReadAsync(scope, url))["message"] as JObject ?? new JObject();
            }
            catch { warning = "Connection counts and activity could not load. Open a connection to view its records, or refresh to retry."; }
        }
        var badgeRows = (counts["count"]?["internal_links_found"] as JArray ?? []).Concat(counts["count"]?["external_links_found"] as JArray ?? []).ToArray();
        return new
        {
            applicable = groups.Count > 0,
            doctype = source.Context.Doctype, name = source.Context.Name, warning,
            activity = (counts["timeline_data"] as JObject)?.Properties().ToDictionary(p => p.Name, p => Number(p.Value) ?? 0),
            activityLabel = Dashboard(meta).Value<string>("heatmap_message"),
            groups = groups.Select(g => new { label = g.Label, items = g.Pages.Select(p => new
            {
                doctype = p.Definition.Doctype,
                count = Number(badgeRows.FirstOrDefault(row => row.Value<string>("doctype") == p.Definition.Doctype)?["count"]),
                openCount = Number(badgeRows.FirstOrDefault(row => row.Value<string>("doctype") == p.Definition.Doctype)?["open_count"]),
                listUrl = source.Context.Doctype == "Payroll Entry" && p.Definition.Doctype == "Salary Slip"
                    ? "/HR/SalarySlip?payrollEntry=" + Uri.EscapeDataString(source.Context.Name)
                    : source.Context.Doctype == "Payroll Entry" && p.Definition.Doctype == "Journal Entry"
                    ? "/HR/JournalEntry?referenceType=Payroll%20Entry&referenceName=" + Uri.EscapeDataString(source.Context.Name)
                    : (p.Definition.Doctype == "Journal Entry" ? "/HR/JournalEntry?connectionsFrom=" : "/Connections/Records?token=")
                        + Uri.EscapeDataString(token) + "&type=" + Uri.EscapeDataString(p.Definition.Doctype),
                createUrl = p.CreateAction == null || !source.Actor.IsAdmin ? null : "/" + p.Controller + "/" + p.CreateAction
                    + "?connectionsFrom=" + Uri.EscapeDataString(token) + "&connectionType=" + Uri.EscapeDataString(p.Definition.Doctype)
            }) })
        };
    }
    private async Task<(ErpConnectionsContext Context, ErpConnectionPage Page, JArray Filters)> RelatedAsync(HttpContext http, string token, string type)
    {
        var source = await AuthorizeAsync(http, token);
        var meta = await MetadataAsync(source.Context.Doctype);
        var groups = await GroupsAsync(http, meta, source.Actor);
        var page = groups.SelectMany(g => g.Pages).FirstOrDefault(p => p.Definition.Doctype == type)
            ?? throw new InvalidOperationException("This connection does not have an accessible app page.");
        var dashboard = Dashboard(meta);
        var internalLink = dashboard["internal_links"]?[type] ?? dashboard["internal_and_external_links"]?[type];
        var names = new List<string>();
        if (internalLink?.Type == JTokenType.String && source.Document[internalLink.ToString()]?.Type == JTokenType.String)
            names.Add(source.Document[internalLink.ToString()]!.ToString());
        else if (internalLink is JArray fields && fields.Count == 2)
            names.AddRange((source.Document[fields[0]!.ToString()] as JArray ?? []).Select(row => row.Value<string>(fields[1]!.ToString()) ?? "").Where(n => n.Length > 0));
        var filters = new JArray();
        if (type == "Journal Entry" && source.Context.Doctype == "Payroll Entry")
        {
            filters.Add(new JArray("Journal Entry Account", "reference_type", "=", source.Context.Doctype));
            filters.Add(new JArray("Journal Entry Account", "reference_name", "=", source.Context.Name));
            return (source.Context, page, filters);
        }
        if (names.Count > 0) filters.Add(new JArray("name", "in", new JArray(names.Distinct())));
        else
        {
            var field = dashboard["non_standard_fieldnames"]?[type]?.ToString() ?? dashboard.Value<string>("fieldname");
            if (string.IsNullOrWhiteSpace(field)) filters.Add(new JArray("name", "in", new JArray()));
            else
            {
                filters.Add(new JArray(field, "=", source.Context.Name));
                if (dashboard["dynamic_links"]?[field] is JArray dynamic && dynamic.Count == 2)
                    filters.Add(new JArray(dynamic[1]!.ToString(), "=", dynamic[0]!.ToString()));
            }
        }
        return (source.Context, page, filters);
    }
    public async Task<object> PrefillAsync(HttpContext http, string token, string type)
    {
        var source = await AuthorizeAsync(http, token);
        var relation = await RelatedAsync(http, token, type);
        if (!source.Actor.IsAdmin || relation.Page.CreateAction == null) throw new InvalidOperationException("You cannot create this connected record.");
        var meta = await MetadataAsync(type);
        var fields = (meta["fields"] as JArray ?? []).OfType<JObject>().ToArray();
        var values = new Dictionary<string, string>();
        foreach (var filter in relation.Filters.OfType<JArray>())
        {
            if (filter.Count == 3 && filter[1]!.ToString() == "=" && fields.Any(f => f.Value<string>("fieldname") == filter[0]!.ToString()))
                values[filter[0]!.ToString()] = filter[2]!.ToString();
        }
        foreach (var field in new[] { "employee", "employee_name", "company" })
        {
            var value = source.Context.Doctype == "Employee" && field == "employee" ? source.Context.Name : source.Document.Value<string>(field);
            if (!string.IsNullOrWhiteSpace(value) && fields.Any(f => f.Value<string>("fieldname") == field)) values[field] = value;
        }
        return new { values };
    }
    public async Task<ConnectedRecords> RecordsAsync(HttpContext http, string token, string type)
    {
        var relation = await RelatedAsync(http, token, type);
        var fields = type == "Journal Entry"
            ? "[\"name\",\"title\",\"company\",\"voucher_type\",\"docstatus\",\"posting_date\",\"total_debit\",\"cheque_no\"]"
            : "[\"name\",\"docstatus\",\"modified\"]";
        var rows = await new ErpNextListReader(erp.GetAsync).ReadAsync(type, fields, relation.Filters, distinctNames: true);
        return new(relation.Context, relation.Page, rows);
    }
    private static string ListUrl(ErpConnectionPage page, JObject dashboard, ErpConnectionsContext source, JObject document)
    {
        if (source.Doctype == "Payroll Entry" && page.Definition.Doctype == "Salary Slip")
            return "/HR/SalarySlip?payrollEntry=" + Uri.EscapeDataString(source.Name);
        var values = new Dictionary<string, string>();
        var field = dashboard["non_standard_fieldnames"]?[page.Definition.Doctype]?.ToString() ?? dashboard.Value<string>("fieldname");
        void Add(string? name, string? value)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value)) return;
            var parameter = page.ListParameters.FirstOrDefault(p => ErpConnectionsCatalog.Normalize(p) == ErpConnectionsCatalog.Normalize(name));
            if (parameter != null) values.TryAdd(parameter, value);
        }
        Add(field, source.Name);
        Add("employee", source.Doctype == "Employee" ? source.Name : document.Value<string>("employee"));
        Add("company", document.Value<string>("company"));
        var url = "/" + page.Controller + "/" + page.ListAction;
        return values.Count == 0 ? url : url + "?" + string.Join("&", values.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    }
    private static int? Number(JToken? value) => int.TryParse(value?.ToString(), out var count) ? count : null;
}
