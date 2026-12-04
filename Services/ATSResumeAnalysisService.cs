using System.Globalization;
using Erp_Aits.Models;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ATSResumeAnalysisService(Func<string, Task<string>> get)
{
    public async Task ReadAsync(ATSResumeAnalysisReport model)
    {
        Validate(model);
        // Desk's report is authoritative; local SQL candidates may be stale or unrelated.
        var json = await get("/api/method/frappe.desk.query_report.run?report_name=ATS%20Resume%20Analysis%20Report"
            + "&filters=%7B%7D&ignore_prepared_report=true");
        Parse(model, json);
        ApplyFilters(model);
    }

    private static void Validate(ATSResumeAnalysisReport model)
    {
        if (model.MinScore is < 0 or > 100)
            throw new InvalidOperationException("Minimum ATS score must be between 0 and 100.");
    }

    public static void Parse(ATSResumeAnalysisReport model, string json)
    {
        model.Loaded = false;
        model.Columns.Clear();
        model.Rows.Clear();
        var message = JObject.Parse(json)["message"] as JObject
            ?? throw new InvalidOperationException("ERPNext did not return the ATS Resume Analysis Report.");
        if (message["prepared_report"]?.Value<bool?>() == true)
            throw new InvalidOperationException("ERPNext queued this report. Refresh after processing completes.");
        if (message["columns"] is not JArray columns || message["result"] is not JArray rows)
            throw new InvalidOperationException("ERPNext returned an incomplete ATS Resume Analysis Report.");
        foreach (var column in columns)
        {
            if (column is not JObject || string.IsNullOrWhiteSpace(column["fieldname"]?.ToString()))
                throw new InvalidOperationException("ERPNext returned an unsupported ATS report column.");
            model.Columns.Add(new(column["fieldname"]!.ToString(), column["label"]?.ToString() ?? column["fieldname"]!.ToString()));
        }
        if (rows.Count > 0 && columns.Count == 0)
            throw new InvalidOperationException("ERPNext returned ATS rows without column definitions.");
        foreach (var row in rows)
        {
            if (row is not JObject && row is not JArray)
                throw new InvalidOperationException("ERPNext returned an unsupported ATS report row.");
            model.Rows.Add(model.Columns.Select((column, index) =>
                (row is JObject ? row[column.Field] : (index < ((JArray)row).Count ? row[index] : null))?.ToString() ?? "").ToList());
        }
        model.Loaded = true;
    }

    public static void ApplyFilters(ATSResumeAnalysisReport model)
    {
        Validate(model);
        int Column(string field, string label) => model.Columns.FindIndex(column =>
            string.Equals(column.Field, field, StringComparison.OrdinalIgnoreCase)
            || string.Equals(column.Label, label, StringComparison.OrdinalIgnoreCase));
        var job = Column("applied_job", "Applied Job");
        var status = Column("candidate_status", "Candidate Status");
        var score = Column("ats_score", "ATS Score");
        if ((!string.IsNullOrWhiteSpace(model.Job) && job < 0)
            || (!string.IsNullOrWhiteSpace(model.Status) && status < 0)
            || (model.MinScore.HasValue && score < 0))
            throw new InvalidOperationException("The ERPNext report does not contain a column required by the selected filters.");
        model.Statuses = status < 0 ? [] : model.Rows.Select(row => row[status]).Where(value => value.Length > 0)
            .Distinct().OrderBy(value => value).ToList();
        model.Rows = model.Rows.Where(row =>
            (string.IsNullOrWhiteSpace(model.Job) || row[job].Contains(model.Job.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(model.Status) || string.Equals(row[status], model.Status.Trim(), StringComparison.OrdinalIgnoreCase))
            && (!model.MinScore.HasValue || (decimal.TryParse(row[score], NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                && value >= model.MinScore.Value))).ToList();
    }
}
