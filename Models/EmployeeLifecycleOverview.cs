namespace Erp_Aits.Models;

public sealed class EmployeeLifecycleOverview
{
    public int? PendingOnboarding { get; set; }
    public int? OpenGrievances { get; set; }
    public int? PendingSeparation { get; set; }
    public List<LifecycleEntry>? NewHires { get; set; }
    public List<LifecycleEntry>? Exits { get; set; }
    public List<LifecycleEntry>? Training { get; set; }
    public DateTime MonthStart { get; set; }
    public DateTime MonthEnd { get; set; }
    public DateTime WeekStart { get; set; }
    public DateTime WeekEnd { get; set; }
    public bool HasFailures { get; set; }
}

public sealed record LifecycleEntry(string Name, DateTime Date, string Status);

public sealed class LifecycleRecordsViewModel
{
    public string Title { get; set; } = "";
    public string Section { get; set; } = "";
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public List<LifecycleEntry>? Rows { get; set; }
}
