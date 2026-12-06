using System.Net;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Infrastructure.ErpNext;

public sealed record ErpNextErrorDetails(string Message, string? Title, string? ExceptionType)
{
    public string DisplayMessage => string.IsNullOrWhiteSpace(Title) || Message.StartsWith(Title + ":", StringComparison.OrdinalIgnoreCase)
        ? Message
        : Title + ": " + Message;
}

public static class ErpNextErrorFormatter
{
    public static ErpNextApiException ToException(HttpStatusCode statusCode, string? responseBody)
    {
        var details = Parse(responseBody, $"ERPNext returned HTTP {(int)statusCode}.");
        return new ErpNextApiException(details.DisplayMessage, statusCode, responseBody, null, details.Title, details.ExceptionType);
    }

    public static ErpNextErrorDetails Parse(string? value, string fallback = "Unknown ERPNext error.")
    {
        if (string.IsNullOrWhiteSpace(value)) return new(fallback, null, null);
        try
        {
            var start = value.IndexOf('{');
            var end = value.LastIndexOf('}');
            if (start >= 0 && end >= start)
            {
                var json = JObject.Parse(value[start..(end + 1)]);
                var messages = new List<string>();
                string? title = null;
                var encodedMessages = json["_server_messages"]?.ToString();
                if (!string.IsNullOrWhiteSpace(encodedMessages))
                {
                    foreach (var token in JArray.Parse(encodedMessages))
                    {
                        JObject? item = token as JObject;
                        if (token.Type == JTokenType.String)
                        {
                            try { item = JObject.Parse(token.ToString()); }
                            catch { messages.Add(Clean(token.ToString())); }
                        }
                        var message = Clean(item?["message"]?.ToString() ?? "");
                        if (!string.IsNullOrWhiteSpace(message)) messages.Add(message);
                        title ??= Clean(item?["title"]?.ToString() ?? "");
                    }
                }

                var exception = json["exception"]?.ToString();
                if (messages.Count == 0 && !string.IsNullOrWhiteSpace(exception))
                    messages.Add(Clean(exception.Contains(':') ? exception[(exception.IndexOf(':') + 1)..] : exception));

                var exceptionType = json["exc_type"]?.ToString();
                var messageText = string.Join(Environment.NewLine, messages.Where(message => !string.IsNullOrWhiteSpace(message)).Distinct());
                if (!string.IsNullOrWhiteSpace(messageText)) return new(messageText, NullIfEmpty(title), NullIfEmpty(exceptionType));
            }
        }
        catch
        {
            // Preserve a readable version of non-standard ERPNext responses below.
        }

        var cleaned = Clean(value);
        return new(string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned, null, null);
    }

    private static string Clean(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var withLines = Regex.Replace(value, "<br\\s*/?>", "\n", RegexOptions.IgnoreCase);
        var decoded = WebUtility.HtmlDecode(Regex.Replace(withLines, "<[^>]+>", ""));
        decoded = decoded.Replace("\\n", "\n").Replace("\\\"", "\"");
        return string.Join(Environment.NewLine, decoded.Split('\n').Select(line => Regex.Replace(line, "\\s+", " ").Trim()).Where(line => line.Length > 0));
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
