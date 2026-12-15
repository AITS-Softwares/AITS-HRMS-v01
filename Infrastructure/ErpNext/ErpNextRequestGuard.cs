namespace Erp_Aits.Infrastructure.ErpNext;

using Newtonsoft.Json.Linq;

public static class ErpNextRequestGuard
{
    private static readonly HashSet<string> CompanyOwnedResourceTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Account", "Appraisal", "Appointment Letter", "Attendance", "Attendance Request",
        "Branch", "Cost Center", "Department", "Employee", "Employee Advance", "Expense Claim",
        "Employee Grievance", "Employee Performance Feedback", "Goal", "Income Tax Slab",
        "Journal Entry", "Leave Allocation", "Leave Block List", "Payment Entry", "Payroll Entry",
        "Payroll Period", "Project", "Salary Slip", "Salary Structure Assignment"
    };

    public static string RequireRelativeApiPath(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || Uri.TryCreate(url, UriKind.Absolute, out _) ||
            !url.StartsWith('/'))
            throw new InvalidOperationException("ERPNext requests must use an application-relative API path.");

        var path = url.Split('?', '#')[0];
        if (!path.StartsWith("/api/", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal))
            throw new InvalidOperationException("The ERPNext request path is not allowed.");
        return url;
    }

    public static string ScopeCompanyListRequest(string url, string expectedCompany)
    {
        url = RequireRelativeApiPath(url);
        var fragmentIndex = url.IndexOf('#');
        var fragment = fragmentIndex >= 0 ? url[fragmentIndex..] : string.Empty;
        var requestUrl = fragmentIndex >= 0 ? url[..fragmentIndex] : url;
        var queryIndex = requestUrl.IndexOf('?');
        var path = queryIndex >= 0 ? requestUrl[..queryIndex] : requestUrl;
        const string resourcePrefix = "/api/resource/";
        if (!path.StartsWith(resourcePrefix, StringComparison.OrdinalIgnoreCase)) return url;

        var resourcePath = path[resourcePrefix.Length..].TrimEnd('/');
        if (resourcePath.Length == 0 || resourcePath.Contains('/')) return url;

        if (string.IsNullOrWhiteSpace(expectedCompany))
            throw new InvalidOperationException("The ERPNext company mapping is unavailable.");

        var doctype = Uri.UnescapeDataString(resourcePath);
        var parts = queryIndex >= 0
            ? requestUrl[(queryIndex + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries).ToList()
            : new List<string>();
        var filterField = doctype.Equals("Company", StringComparison.OrdinalIgnoreCase)
            ? "name"
            : RequestedFieldsContainCompany(parts) ||
              (RequestedFieldsContainWildcard(parts) && CompanyOwnedResourceTypes.Contains(doctype))
                ? "company"
                : null;
        if (filterField is null) return url;

        AddRequiredCompanyFilter(parts, filterField, expectedCompany.Trim());
        return path + "?" + string.Join("&", parts) + fragment;
    }

    public static void EnsureCompanyBoundary(string url, string responseJson, string expectedCompany)
    {
        if (string.IsNullOrWhiteSpace(responseJson) || string.IsNullOrWhiteSpace(expectedCompany)) return;
        JToken root;
        try { root = JToken.Parse(responseJson); }
        catch { return; }

        foreach (var company in Traverse(root).OfType<JProperty>()
                     .Where(property => property.Name.Equals("company", StringComparison.OrdinalIgnoreCase))
                     .Select(property => property.Value.Type == JTokenType.String ? property.Value.ToString() : null)
                     .Where(value => !string.IsNullOrWhiteSpace(value)))
        {
            if (!SameCompany(company, expectedCompany))
                throw new InvalidOperationException($"ERPNext returned company '{company}' but this tenant is mapped to '{expectedCompany}'.");
        }

        var path = url.Split('?', '#')[0].TrimEnd('/');
        if (!path.Equals("/api/resource/Company", StringComparison.OrdinalIgnoreCase) &&
            !path.StartsWith("/api/resource/Company/", StringComparison.OrdinalIgnoreCase)) return;
        var data = root["data"];
        IEnumerable<string?> names = data is JArray array
            ? array.OfType<JObject>().Select(item => item.Value<string>("name"))
            : data is JObject item ? new[] { item.Value<string>("name") } : [];
        if (names.Any(name => !string.IsNullOrWhiteSpace(name) && !SameCompany(name, expectedCompany)))
            throw new InvalidOperationException("ERPNext returned a different Company record than the tenant mapping.");
    }

    private static bool SameCompany(string? actual, string expected) =>
        string.Equals(actual?.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool RequestedFieldsContainCompany(IEnumerable<string> parts)
    {
        var fields = GetQueryValue(parts, "fields");
        return fields?.Contains("\"company\"", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool RequestedFieldsContainWildcard(IEnumerable<string> parts)
    {
        var fields = GetQueryValue(parts, "fields");
        return fields?.Contains("\"*\"", StringComparison.Ordinal) == true;
    }

    private static void AddRequiredCompanyFilter(List<string> parts, string field, string company)
    {
        var filterIndex = parts.FindIndex(part => QueryKey(part).Equals("filters", StringComparison.OrdinalIgnoreCase));
        JArray filters;
        if (filterIndex >= 0)
        {
            try { filters = JArray.Parse(QueryValue(parts[filterIndex])); }
            catch { throw new InvalidOperationException("ERPNext list filters could not be safely company-scoped."); }
        }
        else
        {
            filters = new JArray();
        }

        var alreadyScoped = filters.OfType<JArray>().Any(filter =>
            filter.Count >= 3 &&
            string.Equals(filter[0]?.ToString(), field, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(filter[1]?.ToString(), "=", StringComparison.Ordinal) &&
            SameCompany(filter[2]?.ToString(), company));
        if (!alreadyScoped) filters.Add(new JArray(field, "=", company));

        var encoded = "filters=" + Uri.EscapeDataString(filters.ToString(Newtonsoft.Json.Formatting.None));
        if (filterIndex >= 0) parts[filterIndex] = encoded;
        else parts.Add(encoded);
    }

    private static string? GetQueryValue(IEnumerable<string> parts, string key)
    {
        var part = parts.FirstOrDefault(candidate => QueryKey(candidate).Equals(key, StringComparison.OrdinalIgnoreCase));
        return part is null ? null : QueryValue(part);
    }

    private static string QueryKey(string part)
    {
        var equals = part.IndexOf('=');
        var value = equals >= 0 ? part[..equals] : part;
        return Uri.UnescapeDataString(value.Replace('+', ' '));
    }

    private static string QueryValue(string part)
    {
        var equals = part.IndexOf('=');
        var value = equals >= 0 ? part[(equals + 1)..] : string.Empty;
        return Uri.UnescapeDataString(value.Replace('+', ' '));
    }

    private static IEnumerable<JToken> Traverse(JToken token)
    {
        yield return token;
        if (token is not JContainer container) yield break;
        foreach (var child in container.Children())
        foreach (var descendant in Traverse(child))
            yield return descendant;
    }
}
