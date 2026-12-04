namespace Erp_Aits.Models;

public sealed class AttendanceReportViewModel
{
    public int Month { get; set; }
    public int Year { get; set; }
    public string Company { get; set; } = "";
    public string Employee { get; set; } = "";
    public string Department { get; set; } = "";
    public string Branch { get; set; } = "";
    public string GroupBy { get; set; } = "";
    public bool IncludeCompanyDescendants { get; set; } = true;
    public bool SummarizedView { get; set; }
    public List<string> Companies { get; set; } = new();
    public List<string> Departments { get; set; } = new();
    public List<string> Branches { get; set; } = new();
    public List<AttendanceReportColumn> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
    public string? Error { get; set; }
    public string? FilterWarning { get; set; }
    public string? ChartJson { get; set; }
    public bool Loaded { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}

public sealed record AttendanceReportColumn(string Field, string Label);
