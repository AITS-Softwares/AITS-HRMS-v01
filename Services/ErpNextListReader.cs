using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

// Returns a complete, validated result or throws. Never returns a partial list.
public sealed class ErpNextListReader(Func<string, Task<string>> get)
{
    public async Task<JArray> ReadAsync(string doctype, string fieldsJson, JArray? filters = null, bool distinctNames = false)
    {
        var result = new JArray();
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var start = 0; ;)
        {
            var url = "/api/resource/" + Uri.EscapeDataString(doctype)
                + "?fields=" + Uri.EscapeDataString(fieldsJson)
                + "&filters=" + Uri.EscapeDataString((filters ?? new JArray()).ToString(Formatting.None))
                + "&order_by=name%20asc&limit_page_length=500&limit_start=" + start;
            var page = JObject.Parse(await get(url))["data"] as JArray
                ?? throw new InvalidOperationException("Missing list response for " + doctype);
            if (page.Count == 0) return result;
            foreach (var row in page)
            {
                if (row is not JObject || row["name"]?.Type != JTokenType.String
                    || string.IsNullOrWhiteSpace(row.Value<string>("name")))
                    throw new InvalidOperationException("Invalid or repeated record in " + doctype);
                if (!names.Add(row.Value<string>("name")!))
                {
                    if (distinctNames) continue;
                    throw new InvalidOperationException("Invalid or repeated record in " + doctype);
                }
                result.Add(row);
            }
            start += page.Count;
        }
    }

    public static JArray Filters(params (string Field, string Operator, object Value)[] filters) =>
        new(filters.Select(filter => new JArray(filter.Field, filter.Operator, filter.Value)));
}
