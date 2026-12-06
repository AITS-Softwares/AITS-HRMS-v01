namespace Erp_Aits.Models;

public sealed record WorkflowActor(string Email, string Role, string Employee, bool IsAdmin)
{
    public string[] Roles => IsAdmin ? ["HR User", "HR Manager", "Accounts User", "Accounts Manager", "Expense Approver", "Employee"]
        : Role == "Manager" ? ["HR User", "Expense Approver"] : Role == "User" ? ["Employee"] : [];
}
public sealed record WorkflowPanelTarget(string Module, string Id);
public sealed record WorkflowHistoryItem(string At, string By, string Text);
public sealed record ApprovalWorkflowPanel(string Module, string Id, bool Configured, string Name, string State,
    string Modified, string[] PendingRoles, string[] Actions, WorkflowHistoryItem[] History, string? HistoryWarning, bool CanEdit)
{
    public int DocStatus { get; init; }
    public bool CanProcess { get; init; }
    public string ProcessingStatus { get; init; } = "";
    public string ProcessingError { get; init; } = "";
    public bool SalarySlipsCreated { get; init; }
    public bool SalarySlipsSubmitted { get; init; }
    public bool CanSelectPayrollEmployees { get; init; }
}
