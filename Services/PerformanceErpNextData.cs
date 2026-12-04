using System.Security.Cryptography;
using System.Text;
using Erp_Aits.Infrastructure.ErpNext;
using Microsoft.AspNetCore.WebUtilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class PerformanceErpNextData
{
    private readonly Func<string, Task<string>> _get;
    private readonly ErpNextReadCache _cache;
    private readonly string _scope;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    public PerformanceErpNextData(ErpNextService erp, ErpNextReadCache cache, ErpNextConnectionResolver resolver)
        : this(erp.GetAsync, cache, Scope(resolver)) { }

    public PerformanceErpNextData(Func<string, Task<string>> get, ErpNextReadCache cache, string scope)
    {
        _get = get; _cache = cache; _scope = scope;
    }

    private static string Scope(ErpNextConnectionResolver resolver)
    {
        var connection = resolver.Resolve();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            connection.BaseUrl + "\n" + connection.ApiKey + "\n" + connection.ApiSecret)));
    }

    public void Invalidate() => _cache.Invalidate(_scope);

    public Task<string> GetAsync(string url) => _cache.ReadAsync(_scope, url, () => FetchAsync(url), Lifetime);

    public async Task<JObject> DocumentAsync(string doctype, string name, bool fresh = false)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("An ERPNext document ID is required.");
        var url = "/api/resource/" + Uri.EscapeDataString(doctype) + "/" + Uri.EscapeDataString(name);
        return Document(fresh ? await _get(url) : await GetAsync(url));
    }

    public async Task<JArray> ListAsync(string doctype) => (JArray)JObject.Parse(await GetAsync(
        "/api/resource/" + Uri.EscapeDataString(doctype) + "?fields=%5B%22*%22%5D&limit_page_length=500"))["data"]!;

    public static JObject Document(string json) => JObject.Parse(json)["data"] as JObject
        ?? throw new InvalidOperationException("ERPNext did not return the requested document.");

    private async Task<string> FetchAsync(string url)
    {
        var path = url.Split('?')[0];
        if (path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length != 3)
        {
            var json = await _get(url);
            Document(json); // A missing/failed document must never become a cached success.
            return json;
        }

        var query = QueryHelpers.ParseQuery(url.Contains('?') ? url[(url.IndexOf('?') + 1)..] : "")
            .ToDictionary(pair => pair.Key, pair => (string?)pair.Value.ToString());
        var size = query.TryGetValue("limit_page_length", out var limit) && int.TryParse(limit, out var requested) && requested > 0
            ? Math.Min(requested, 1000) : 500;
        query["limit_page_length"] = size.ToString();
        query.TryAdd("order_by", "name asc");
        var result = new JArray();
        for (var start = 0; ; start += size)
        {
            query["limit_start"] = start.ToString();
            var page = JObject.Parse(await _get(QueryHelpers.AddQueryString(path, query)))["data"] as JArray
                ?? throw new InvalidOperationException("ERPNext did not return the requested list.");
            foreach (var row in page) result.Add(row);
            if (page.Count < size) break;
        }
        return new JObject { ["data"] = result }.ToString(Formatting.None);
    }
}
