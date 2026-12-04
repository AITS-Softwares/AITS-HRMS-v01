namespace Erp_Aits.Models;

public sealed class ATSResumeAnalysisReport
{
    public string Job { get; set; } = "";
    public string Status { get; set; } = "";
    public decimal? MinScore { get; set; }
    public string? Error { get; set; }
    public bool Loaded { get; set; }
    public List<ATSResumeAnalysisColumn> Columns { get; set; } = new();
    public List<List<string>> Rows { get; set; } = new();
    public List<string> Statuses { get; set; } = new();
}

public sealed record ATSResumeAnalysisColumn(string Field, string Label);
