using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Erp_Aits.Infrastructure.ErpNext;
using Erp_Aits.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ErpNextApprovalWorkflows(
    ErpNextService erp,
    ErpNextConnectionResolver resolver,
    ILogger<ErpNextApprovalWorkflows> logger)
{
    public static readonly string[] Modules = ["Employee", "Payroll Entry", "Expense Claim"];
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private readonly Dictionary<string, JObject?> _workflows = new();
    private readonly string _tenantScope = resolver.Resolve().TenantScope;
    public static string DefaultName(string module) => "HRMS " + module + " Approval";
    private static void ValidateModule(string module)
    {
        if (!Modules.Contains(module)) throw new InvalidOperationException("Unsupported approval module.");
    }
    private async Task<JArray> ListAsync(string type, string[] fields, JArray filters, int limit = 0) =>
        JObject.Parse(await erp.GetAsync("/api/resource/" + Uri.EscapeDataString(type) + "?fields="
            + Uri.EscapeDataString(JsonConvert.SerializeObject(fields)) + "&filters="
            + Uri.EscapeDataString(filters.ToString(Formatting.None)) + "&limit_page_length=" + limit))["data"] as JArray
            ?? throw new InvalidOperationException("ERPNext returned an incomplete approval response.");

    public async Task<JObject?> WorkflowAsync(string module)
    {
        ValidateModule(module);
        if (_workflows.TryGetValue(module, out var cached)) return cached;
        var rows = await ListAsync("Workflow", ["name"], new JArray(new JArray("document_type", "=", module), new JArray("is_active", "=", 1)), 2);
        if (rows.Count > 1) throw new InvalidOperationException("More than one active workflow exists. Review ERPNext workflow configuration.");
        JObject? workflow = null;
        if (rows.Count == 1)
            workflow = JObject.Parse(await erp.GetAsync("/api/resource/Workflow/" + Uri.EscapeDataString(rows[0].Value<string>("name")!)))["data"] as JObject
                ?? throw new InvalidOperationException("The active workflow could not be loaded.");
        _workflows[module] = workflow;
        return workflow;
    }

    public async Task<JObject> DocumentAsync(string module, string id)
    {
        ValidateModule(module);
        if (string.IsNullOrWhiteSpace(id) || id.Length > 140 || id.Any(char.IsControl)) throw new InvalidOperationException("Invalid record ID.");
        return JObject.Parse(await erp.GetAsync("/api/resource/" + Uri.EscapeDataString(module) + "/" + Uri.EscapeDataString(id)))["data"] as JObject
            ?? throw new InvalidOperationException("The approval record was not found.");
    }

    public static void CheckScope(WorkflowActor actor, string module, JObject doc)
    {
        if (actor.IsAdmin) return; // This app uses one configured ERPNext business connection.
        var employee = module == "Employee" ? doc.Value<string>("name") : doc.Value<string>("employee");
        var own = !string.IsNullOrWhiteSpace(actor.Employee) && employee == actor.Employee;
        var approver = string.Equals(doc.Value<string>("expense_approver"), actor.Email, StringComparison.OrdinalIgnoreCase);
        if (module == "Payroll Entry" && actor.Role == "Manager") return;
        if (module == "Employee" && (actor.Role == "Manager" || own)) return;
        if (module == "Expense Claim" && (own || (actor.Role == "Manager" && approver))) return;
        throw new InvalidOperationException("You cannot access this record's approvals.");
    }

    private static string CurrentState(JObject workflow, JObject doc) => doc.Value<string>(workflow.Value<string>("workflow_state_field") ?? "workflow_state") ?? "";
    private static bool CanEdit(WorkflowActor actor, JObject workflow, JObject doc)
    {
        var state = CurrentState(workflow, doc);
        if (workflow.Value<string>("name") == DefaultName(doc.Value<string>("doctype") ?? "") && state is not ("Draft" or "Rejected")) return false;
        var row = (workflow["states"] as JArray ?? []).FirstOrDefault(row => row.Value<string>("state") == state);
        return row != null && actor.Roles.Contains(row.Value<string>("allow_edit"));
    }

    private async Task<JArray> TransitionsAsync(JObject doc) =>
        JObject.Parse(await erp.PostMethodAsync("/api/method/frappe.model.workflow.get_transitions", new { doc = doc.ToString(Formatting.None) }))["message"] as JArray
            ?? throw new InvalidOperationException("ERPNext did not return workflow actions.");

    public async Task<ApprovalWorkflowPanel> PanelAsync(string module, string id, WorkflowActor actor)
    {
        var doc = await DocumentAsync(module, id);
        CheckScope(actor, module, doc);
        var workflow = await WorkflowAsync(module);
        if (workflow == null)
        {
            var nativeSlips = module == "Payroll Entry" ? await PayrollSlipState.ReadAsync(erp.GetAsync, id, doc) : null;
            return new(module, id, false, "", "", doc.Value<string>("modified") ?? "", [], [], [], null, true)
            {
            DocStatus = doc.Value<int?>("docstatus") ?? 0,
            CanProcess = module == "Payroll Entry" && actor.IsAdmin && doc.Value<int?>("docstatus") is 0 or 1,
            ProcessingStatus = doc.Value<string>("status") ?? "",
            ProcessingError = Plain(doc.Value<string>("error_message") ?? ""),
            SalarySlipsCreated = nativeSlips?.HasSlips ?? false,
            SalarySlipsSubmitted = nativeSlips?.Submitted ?? false
            };
        }
        var state = CurrentState(workflow, doc);
        var transitions = await TransitionsAsync(doc);
        var pending = (workflow["transitions"] as JArray ?? []).Where(row => row.Value<string>("state") == state)
            .Select(row => row.Value<string>("allowed") ?? "").Distinct().ToArray();
        var actions = transitions.Where(row => actor.Roles.Contains(row.Value<string>("allowed")))
            .Select(row => row.Value<string>("action") ?? "").Distinct().ToArray();
        WorkflowHistoryItem[] history = [];
        string? historyWarning = null;
        try
        {
            var url = "/api/resource/Comment?fields=" + Uri.EscapeDataString("[\"creation\",\"comment_by\",\"owner\",\"content\",\"comment_type\"]")
                + "&filters=" + Uri.EscapeDataString(new JArray(new JArray("reference_doctype", "=", module), new JArray("reference_name", "=", id),
                    new JArray("comment_type", "in", new JArray("Workflow", "Comment"))).ToString(Formatting.None))
                + "&order_by=creation%20desc&limit_page_length=30";
            var rows = JObject.Parse(await erp.GetAsync(url))["data"] as JArray ?? [];
            history = rows.Where(row => row.Value<string>("comment_type") == "Workflow" || (row.Value<string>("content") ?? "").Contains("HRMS approval:"))
                .Select(row => new WorkflowHistoryItem(row.Value<string>("creation") ?? "", row.Value<string>("comment_by") ?? row.Value<string>("owner") ?? "",
                    Plain(row.Value<string>("content") ?? ""))).ToArray();
        }
        catch (Exception ex) { logger.LogWarning(ex, "Approval history could not load for {Module}/{Id}", module, id); historyWarning = "Approval history is unavailable. Refresh to retry."; }
        var salarySlipsCreated = doc.Value<int?>("salary_slips_created") == 1;
        var salarySlipsSubmitted = doc.Value<int?>("salary_slips_submitted") == 1;
        if (module == "Payroll Entry")
        {
            try
            {
                var slips = await ListAsync("Salary Slip", ["docstatus"], new JArray(
                    new JArray("payroll_entry", "=", id), new JArray("docstatus", "!=", 2)), 500);
                salarySlipsCreated |= slips.Count > 0;
                salarySlipsSubmitted |= slips.Count > 0 && slips.All(slip => slip.Value<int?>("docstatus") == 1);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Salary Slip state could not load for Payroll Entry/{Id}; saved Payroll Entry flags will be used", id);
            }
        }
        return new(module, id, true, workflow.Value<string>("name") ?? "", state, doc.Value<string>("modified") ?? "", pending, actions, history, historyWarning, CanEdit(actor, workflow, doc))
        {
            DocStatus = doc.Value<int?>("docstatus") ?? 0,
            CanProcess = actor.IsAdmin && doc.Value<int?>("docstatus") == 1,
            ProcessingStatus = doc.Value<string>("status") ?? "",
            ProcessingError = Plain(doc.Value<string>("error_message") ?? ""),
            SalarySlipsCreated = salarySlipsCreated,
            SalarySlipsSubmitted = salarySlipsSubmitted,
            CanSelectPayrollEmployees = actor.IsAdmin && doc.Value<int?>("docstatus") == 0 && !salarySlipsCreated
        };
    }

    public async Task<string?> ApplyAsync(string module, string id, string action, string modified, string? note, WorkflowActor actor, string[]? selectedEmployees = null)
    {
        if (string.IsNullOrWhiteSpace(action) || action.Length > 140 || (note?.Length ?? 0) > 2000) throw new InvalidOperationException("Invalid approval action or comment.");
        var gate = Gates.GetOrAdd(_tenantScope + ":" + module + "/" + id, _ => new SemaphoreSlim(1));
        if (!await gate.WaitAsync(0)) throw new InvalidOperationException("This record is being processed. Refresh before retrying.");
        try
        {
            var doc = await DocumentAsync(module, id);
            CheckScope(actor, module, doc);
            if (string.IsNullOrWhiteSpace(modified) || doc.Value<string>("modified") != modified)
                throw new InvalidOperationException("The record changed. Refresh its approval status before acting.");
            var workflow = await WorkflowAsync(module) ?? throw new InvalidOperationException("Configure a workflow before approving this record.");
            var selected = (selectedEmployees ?? []).Where(employee => !string.IsNullOrWhiteSpace(employee))
                .Distinct(StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
            if (module == "Payroll Entry" && selected.Count > 0 &&
                !action.Contains("Reject", StringComparison.OrdinalIgnoreCase) &&
                !action.Contains("Cancel", StringComparison.OrdinalIgnoreCase))
            {
                if (doc.Value<int?>("docstatus") != 0 || !actor.IsAdmin || await HasActiveSalarySlipsAsync(id))
                    throw new InvalidOperationException("Employee selection can only be changed on a draft Payroll Entry before Salary Slips are created.");
                var rows = doc["employees"] as JArray ?? [];
                var selectedRows = new JArray(rows.Where(row => selected.Contains(row.Value<string>("employee") ?? "")));
                if (selectedRows.Count != selected.Count)
                    throw new InvalidOperationException("One or more selected employees are no longer in this Payroll Entry. Refresh and select again.");
                if (selectedRows.Count != rows.Count)
                {
                    await erp.PutAsync("/api/resource/Payroll%20Entry/" + Uri.EscapeDataString(id), new JObject { ["employees"] = selectedRows });
                    doc = await DocumentAsync(module, id);
                }
            }
            var transitions = await TransitionsAsync(doc);
            var transition = transitions.FirstOrDefault(row => row.Value<string>("action") == action && actor.Roles.Contains(row.Value<string>("allowed")))
                ?? throw new InvalidOperationException("Your role cannot perform this action in the current workflow state.");
            if (action.Contains("Reject", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(note))
                throw new InvalidOperationException("Enter a reason before rejecting this record.");
            try
            {
                await erp.PostMethodAsync("/api/method/frappe.model.workflow.apply_workflow", new { doc = doc.ToString(Formatting.None), action });
            }
            catch (Exception originalError)
            {
                // A POST can finish in ERPNext while its response is lost or times out.
                // Confirm the authoritative state before telling the user to retry a
                // non-idempotent workflow action.
                try
                {
                    var confirmed = await DocumentAsync(module, id);
                    if (CurrentState(workflow, confirmed) == transition.Value<string>("next_state"))
                        return "Action completed in ERPNext, but its response was interrupted. The refreshed approval state is authoritative; do not repeat the action.";
                }
                catch (Exception confirmationError)
                {
                    logger.LogWarning(confirmationError, "Could not verify uncertain ERPNext workflow result for {Module}/{Id}", module, id);
                }
                if (originalError is ErpNextApiException apiError) throw apiError;
                throw new InvalidOperationException("ERPNext did not complete the approval action: " + originalError.Message, originalError);
            }
            // ERPNext creates its native Workflow audit entry. Add the authenticated
            // app actor as a Comment because this app delegates through its API connection.
            try
            {
                await erp.PostAsync("/api/resource/Comment", new
                {
                    comment_type = "Comment", reference_doctype = module, reference_name = id,
                    content = WebUtility.HtmlEncode($"HRMS approval: {actor.Email} ({actor.Role}) — {action} → {transition.Value<string>("next_state")}. {note}"),
                    comment_by = actor.Email
                });
            }
            catch (Exception ex) { logger.LogError(ex, "Workflow action succeeded but app actor comment failed for {Module}/{Id}", module, id); return "Action applied in ERPNext. Its native history is saved, but the app-user comment could not be added."; }
            var saved = await DocumentAsync(module, id);
            if (CurrentState(workflow, saved) != transition.Value<string>("next_state"))
                return "ERPNext accepted the action and may still be processing it. Refresh approval status before trying again.";
            return null;
        }
        finally { gate.Release(); }
    }

    public async Task GuardAsync(string module, string id, string operation, WorkflowActor actor)
    {
        var workflow = await WorkflowAsync(module);
        if (workflow == null) return;
        var doc = await DocumentAsync(module, id);
        CheckScope(actor, module, doc);
        if (operation is "submit" or "cancel") throw new InvalidOperationException("Use the Approval Workflow actions on this record instead of direct Submit or Cancel.");
        if (operation == "employee-selection")
        {
            if (module != "Payroll Entry" || !actor.IsAdmin || doc.Value<int?>("docstatus") != 0 || await HasActiveSalarySlipsAsync(id))
                throw new InvalidOperationException("Employees can only be changed on a draft Payroll Entry before Salary Slips are created.");
            return;
        }
        if (operation == "process")
        {
            var state = CurrentState(workflow, doc);
            var row = (workflow["states"] as JArray ?? []).FirstOrDefault(row => row.Value<string>("state") == state);
            if (doc.Value<int?>("docstatus") != 1 || row?.Value<string>("doc_status") != "1" || !actor.IsAdmin)
                throw new InvalidOperationException("Finance approval is required before payroll submission or payout processing.");
            return;
        }
        if (!CanEdit(actor, workflow, doc)) throw new InvalidOperationException("This record is locked by its approval workflow. Request changes or wait for approval.");
    }

    private async Task<bool> HasActiveSalarySlipsAsync(string payrollEntryId)
    {
        var slips = await ListAsync("Salary Slip", ["name"], new JArray(
            new JArray("payroll_entry", "=", payrollEntryId),
            new JArray("docstatus", "!=", 2)), 1);
        return slips.Count > 0;
    }

    private static string Plain(string value) => WebUtility.HtmlDecode(Regex.Replace(value, "<[^>]*>", " ")).Trim();
}
