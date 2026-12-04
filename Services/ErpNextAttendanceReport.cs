using Erp_Aits.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ErpNextAttendanceReport(Func<string, Task<string>> get)
{
    public async Task<List<string>> LinksAsync(string doctype)
    {
        var names = new List<string>();
        for (var start = 0; ; start += 500)
        {
            var json = await get("/api/resource/" + Uri.EscapeDataString(doctype)
                + "?fields=%5B%22name%22%5D&order_by=name%20asc&limit_start=" + start + "&limit_page_length=500");
            var rows = JObject.Parse(json)["data"] as JArray
                ?? throw new InvalidOperationException(doctype + " options were not returned by ERPNext.");
            names.AddRange(rows.Select(row => row["name"]?.ToString() ?? "").Where(name => name.Length > 0));
            if (rows.Count < 500) return names.Distinct(StringComparer.Ordinal).ToList();
        }
    }

    public static JObject Filters(AttendanceReportViewModel model)
    {
        if (model.Month is < 1 or > 12 || model.Year is < 1900 or > 9999)
            throw new InvalidOperationException("Choose a valid month and year.");
        if (string.IsNullOrWhiteSpace(model.Company)) throw new InvalidOperationException("Select a company.");
        if (!new[] { "", "Branch", "Grade", "Department", "Designation" }.Contains(model.GroupBy))
            throw new InvalidOperationException("Choose a supported grouping.");
        var filters = new JObject {
            ["filter_based_on"] = "Month", ["month"] = model.Month, ["year"] = model.Year,
            ["company"] = model.Company, ["include_company_descendants"] = model.IncludeCompanyDescendants ? 1 : 0,
            ["summarized_view"] = model.SummarizedView ? 1 : 0
        };
        foreach (var (field, value) in new[] { ("employee", model.Employee), ("department", model.Department),
            ("branch", model.Branch), ("group_by", model.GroupBy) })
            if (!string.IsNullOrWhiteSpace(value)) filters[field] = value.Trim();
        return filters;
    }

    public async Task ReadAsync(AttendanceReportViewModel model)
    {
        var filters = Filters(model);
        var json = await get("/api/method/frappe.desk.query_report.run?report_name=Monthly%20Attendance%20Sheet&filters="
            + Uri.EscapeDataString(filters.ToString(Formatting.None)) + "&ignore_prepared_report=true");
        Parse(model, json);
    }

    public static void Parse(AttendanceReportViewModel model, string json)
    {
        model.Loaded = false;
        model.Columns.Clear(); model.Rows.Clear();
        var message = JObject.Parse(json)["message"] as JObject
            ?? throw new InvalidOperationException("ERPNext did not return the attendance report.");
        if (message["prepared_report"]?.Value<bool?>() == true)
            throw new InvalidOperationException("ERPNext queued this report. Run it again after processing completes.");
        if (message["columns"] is not JArray columns || message["result"] is not JArray rows)
            throw new InvalidOperationException("ERPNext returned an incomplete attendance report.");
        foreach (var column in columns)
        {
            if (column is not JObject || string.IsNullOrWhiteSpace(column["fieldname"]?.ToString()))
                throw new InvalidOperationException("ERPNext returned an unsupported attendance column.");
            model.Columns.Add(new(column["fieldname"]!.ToString(), column["label"]?.ToString() ?? column["fieldname"]!.ToString()));
        }
        if (rows.Count > 0 && columns.Count == 0)
            throw new InvalidOperationException("Attendance rows have no column definitions.");
        foreach (var row in rows)
        {
            if (row is not JObject && row is not JArray)
                throw new InvalidOperationException("ERPNext returned an unsupported attendance row.");
            model.Rows.Add(model.Columns.Select((column, index) =>
                (row is JObject ? row[column.Field] : (index < ((JArray)row).Count ? row[index] : null))?.ToString() ?? "").ToList());
        }
        model.ChartJson = message["chart"] is JObject chart && chart["data"] is JObject
            ? JsonConvert.SerializeObject(chart["data"], new JsonSerializerSettings { StringEscapeHandling = StringEscapeHandling.EscapeHtml }) : null;
        model.Loaded = true;
        model.ReadAtUtc = DateTime.UtcNow;
    }
}
