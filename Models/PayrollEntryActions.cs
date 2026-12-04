namespace Erp_Aits.Models;

public sealed record PayrollEntryActionResult(string Id, bool Success, string Message, string? JournalEntry = null);
public sealed record PayrollEntryActionBatch(string Action, List<PayrollEntryActionResult> Results);
public sealed record PayrollEntryAccess(bool CanView, bool CanEdit, bool CanDelete, string? Company);
