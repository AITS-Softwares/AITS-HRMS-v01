using System.Net;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ErpNextMethodException(int status, string body)
    : Exception($"ERPNext returned {status}: {body}")
{
    public int StatusCode => status;

    public string WorkflowMessage()
    {
        if (status is 401 or 403) return "ERPNext denied this workflow request. Check the connected account’s workflow permissions.";
        const string fallback = "ERPNext rejected the workflow request. Refresh the record and check its current state.";
        try
        {
            // Only expose Frappe's user-facing validation messages, never the traceback.
            var messages = JObject.Parse(body)["_server_messages"];
            if (messages == null) return fallback;
            var entries = messages as JArray ?? JArray.Parse(messages.ToString());
            foreach (var entry in entries.Reverse())
            {
                var item = entry as JObject ?? JObject.Parse(entry.ToString());
                var text = item.Value<string>("message");
                if (string.IsNullOrWhiteSpace(text)) continue;
                var plain = Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", " ")), @"\s+", " ").Trim();
                if (plain.Length > 0) return "ERPNext rejected the action. " + (plain.Length > 800 ? plain[..800] + "…" : plain);
            }
        }
        catch (JsonException) { }
        return fallback;
    }
}
