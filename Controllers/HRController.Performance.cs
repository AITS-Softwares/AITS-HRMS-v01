using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers;

public partial class HRController
{
    private readonly PerformanceErpNextData _performanceData;

    private ActionResult PerformanceDataError(Exception error)
    {
        Response.StatusCode = StatusCodes.Status502BadGateway;
        return View("PerformanceDataError", "Performance information is temporarily unavailable. Please try again.");
    }

    private static bool PerformanceContains(string? value, string? filter) => string.IsNullOrWhiteSpace(filter)
        || (value ?? "").Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase);

    public async Task<ActionResult> Performance(bool refresh = false)
    {
        try
        {
            if (refresh) _performanceData.Invalidate();
            var goals = _performanceData.ListAsync("Goal");
            var feedback = _performanceData.ListAsync("Employee Performance Feedback");
            var appraisals = _performanceData.ListAsync("Appraisal");
            await Task.WhenAll(goals, feedback, appraisals);
            ViewBag.GoalCount = goals.Result.Count;
            ViewBag.FeedbackCount = feedback.Result.Count;
            ViewBag.DraftAppraisalCount = appraisals.Result.Count(row => row.Value<int?>("docstatus") == 0);
            return View();
        }
        catch (Exception ex) { return PerformanceDataError(ex); }
    }

    [HttpGet("HR/Goal")]
    public async Task<ActionResult> Goal(string? id, string? goalName, string? status, string? employee,
        DateTime? startDate, DateTime? endDate, string? appraisalCycle, bool refresh = false)
    {
        ViewBag.IdFilter = id; ViewBag.GoalNameFilter = goalName; ViewBag.StatusFilter = status;
        ViewBag.EmployeeFilter = employee; ViewBag.StartDateFilter = startDate;
        ViewBag.EndDateFilter = endDate; ViewBag.AppraisalCycleFilter = appraisalCycle;
        try
        {
            if (refresh) _performanceData.Invalidate();
            var rows = (await _performanceData.ListAsync("Goal")).Select(MapErpGoal).Where(row =>
                PerformanceContains(row.ErpNextId, id) && PerformanceContains(row.GoalName, goalName)
                && PerformanceContains(row.Employee, employee) && PerformanceContains(row.AppraisalCycle, appraisalCycle)
                && (string.IsNullOrWhiteSpace(status) || string.Equals(row.Status, status, StringComparison.OrdinalIgnoreCase))
                && (!startDate.HasValue || row.StartDate >= startDate) && (!endDate.HasValue || row.EndDate <= endDate)).ToList();
            return View(rows);
        }
        catch (Exception ex) { return PerformanceDataError(ex); }
    }

    [HttpGet]
    public async Task<ActionResult> GoalDetails(string id)
    {
        try { return View(MapErpGoal(await _performanceData.DocumentAsync("Goal", id))); }
        catch (Exception ex) { return PerformanceDataError(ex); }
    }

    [HttpPost("HR/CreateGoal"), ValidateAntiForgeryToken]
    public async Task<ActionResult> CreateGoal(Goal model)
    {
        try
        {
            ValidateDirectGoal(model);
            var response = await _erpNextService.PostAsync("/api/resource/Goal", BuildGoalPayload(model));
            _performanceData.Invalidate();
            var name = PerformanceCreatedName(response);
            TempData["Success"] = "Goal created in ERPNext.";
            return RedirectToAction(nameof(GoalDetails), new { id = name });
        }
        catch (Exception ex) { TempData["ErpNextError"] = CleanGoalErpError(ex.Message); return RedirectToAction(nameof(CreateGoal)); }
    }

    [HttpPost("HR/UpdateGoal/{id}"), ValidateAntiForgeryToken]
    public async Task<ActionResult> UpdateGoal(string id, Goal model)
    {
        try
        {
            var current = MapErpGoal(await _performanceData.DocumentAsync("Goal", id, fresh: true));
            model.Employee = current.Employee;
            ValidateDirectGoal(model);
            await _erpNextService.PutAsync("/api/resource/Goal/" + Uri.EscapeDataString(id), BuildGoalPayload(model));
            _performanceData.Invalidate();
            TempData["Success"] = "Goal saved in ERPNext.";
        }
        catch (Exception ex) { TempData["ErpNextError"] = CleanGoalErpError(ex.Message); }
        return RedirectToAction(nameof(GoalDetails), new { id });
    }

    [HttpPost("HR/DeleteGoal/{id}"), ValidateAntiForgeryToken]
    public async Task<ActionResult> DeleteGoal(string id)
    {
        try
        {
            await _performanceData.DocumentAsync("Goal", id, fresh: true);
            await _erpNextService.DeleteAsync("/api/resource/Goal/" + Uri.EscapeDataString(id));
            _performanceData.Invalidate();
            TempData["Success"] = "Goal deleted from ERPNext.";
            return RedirectToAction(nameof(Goal));
        }
        catch (Exception ex) { TempData["ErpNextError"] = CleanGoalErpError(ex.Message); return RedirectToAction(nameof(GoalDetails), new { id }); }
    }

    private static void ValidateDirectGoal(Goal model)
    {
        if (string.IsNullOrWhiteSpace(model.GoalName) || string.IsNullOrWhiteSpace(model.Employee))
            throw new InvalidOperationException("Goal and employee are required.");
        if (model.Progress is < 0 or > 100) throw new InvalidOperationException("Goal progress must be between 0 and 100.");
        if (model.StartDate.HasValue && model.EndDate < model.StartDate)
            throw new InvalidOperationException("The end date must be on or after the start date.");
    }

    [HttpGet("HR/EmployeePerformanceFeedback")]
    public async Task<ActionResult> EmployeePerformanceFeedback(string? id, string? forEmployee, string? employeeName,
        string? reviewer, string? appraisal, bool refresh = false)
    {
        ViewBag.IdFilter = id; ViewBag.ForEmployeeFilter = forEmployee; ViewBag.EmployeeNameFilter = employeeName;
        ViewBag.ReviewerFilter = reviewer; ViewBag.AppraisalFilter = appraisal;
        try
        {
            if (refresh) _performanceData.Invalidate();
            return View((await _performanceData.ListAsync("Employee Performance Feedback")).Select(MapErpEmployeePerformanceFeedback)
                .Where(row => PerformanceContains(row.ErpNextId, id) && PerformanceContains(row.ForEmployee, forEmployee)
                    && PerformanceContains(row.EmployeeName, employeeName) && PerformanceContains(row.Reviewer, reviewer)
                    && PerformanceContains(row.Appraisal, appraisal)).ToList());
        }
        catch (Exception ex) { return PerformanceDataError(ex); }
    }

    [HttpGet]
    public async Task<ActionResult> EmployeePerformanceFeedbackDetails(string id)
    {
        try { return View(MapErpEmployeePerformanceFeedback(await _performanceData.DocumentAsync("Employee Performance Feedback", id))); }
        catch (Exception ex) { return PerformanceDataError(ex); }
    }

    [HttpPost("HR/CreateEmployeePerformanceFeedback"), ValidateAntiForgeryToken]
    public async Task<ActionResult> CreateEmployeePerformanceFeedback(EmployeePerformanceFeedback model)
    {
        try
        {
            await ValidateDirectFeedbackAsync(model);
            var response = await _erpNextService.PostAsync("/api/resource/Employee%20Performance%20Feedback", BuildEmployeePerformanceFeedbackPayload(model));
            _performanceData.Invalidate();
            TempData["Success"] = "Performance feedback created in ERPNext.";
            return RedirectToAction(nameof(EmployeePerformanceFeedbackDetails), new { id = PerformanceCreatedName(response) });
        }
        catch (Exception ex) { TempData["ErpNextError"] = CleanEmployeePerformanceFeedbackErpError(ex.Message); return RedirectToAction(nameof(CreateEmployeePerformanceFeedback)); }
    }

    [HttpPost("HR/UpdateEmployeePerformanceFeedback/{id}"), ValidateAntiForgeryToken]
    public async Task<ActionResult> UpdateEmployeePerformanceFeedback(string id, EmployeePerformanceFeedback model)
    {
        try
        {
            var current = await _performanceData.DocumentAsync("Employee Performance Feedback", id, fresh: true);
            RequirePerformanceStatus(current, 0, "Only draft feedback can be edited.");
            await ValidateDirectFeedbackAsync(model);
            await _erpNextService.PutAsync("/api/resource/Employee%20Performance%20Feedback/" + Uri.EscapeDataString(id), BuildEmployeePerformanceFeedbackPayload(model));
            _performanceData.Invalidate();
            TempData["Success"] = "Performance feedback saved in ERPNext.";
        }
        catch (Exception ex) { TempData["ErpNextError"] = CleanEmployeePerformanceFeedbackErpError(ex.Message); }
        return RedirectToAction(nameof(EmployeePerformanceFeedbackDetails), new { id });
    }

    private async Task ValidateDirectFeedbackAsync(EmployeePerformanceFeedback model)
    {
        if (string.IsNullOrWhiteSpace(model.ForEmployee) || string.IsNullOrWhiteSpace(model.Reviewer) || string.IsNullOrWhiteSpace(model.Appraisal))
            throw new InvalidOperationException("Employee, reviewer, and appraisal are required.");
        if (string.Equals(model.ForEmployee, model.Reviewer, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Employees cannot give feedback to themselves.");
        var appraisal = await _performanceData.DocumentAsync("Appraisal", model.Appraisal, fresh: true);
        if (!string.Equals(appraisal.Value<string>("employee"), model.ForEmployee, StringComparison.Ordinal))
            throw new InvalidOperationException("The selected appraisal does not belong to this employee.");
        if (model.AddedOn == default) model.AddedOn = DateTime.Now;
    }

    [HttpPost("HR/SubmitEmployeePerformanceFeedback/{id}"), ValidateAntiForgeryToken]
    public Task<ActionResult> SubmitEmployeePerformanceFeedback(string id) => ChangePerformanceStatusAsync("Employee Performance Feedback", id, false, nameof(EmployeePerformanceFeedbackDetails));

    [HttpPost("HR/CancelEmployeePerformanceFeedback/{id}"), ValidateAntiForgeryToken]
    public Task<ActionResult> CancelEmployeePerformanceFeedback(string id) => ChangePerformanceStatusAsync("Employee Performance Feedback", id, true, nameof(EmployeePerformanceFeedbackDetails));

    [HttpPost("HR/DeleteEmployeePerformanceFeedback/{id}"), ValidateAntiForgeryToken]
    public async Task<ActionResult> DeleteEmployeePerformanceFeedback(string id)
    {
        try
        {
            var current = await _performanceData.DocumentAsync("Employee Performance Feedback", id, fresh: true);
            if (current.Value<int?>("docstatus") == 1) throw new InvalidOperationException("Cancel submitted feedback before deleting it.");
            await _erpNextService.DeleteAsync("/api/resource/Employee%20Performance%20Feedback/" + Uri.EscapeDataString(id));
            _performanceData.Invalidate();
            TempData["Success"] = "Performance feedback deleted from ERPNext.";
            return RedirectToAction(nameof(EmployeePerformanceFeedback));
        }
        catch (Exception ex) { TempData["ErpNextError"] = CleanEmployeePerformanceFeedbackErpError(ex.Message); return RedirectToAction(nameof(EmployeePerformanceFeedbackDetails), new { id }); }
    }

    public async Task<ActionResult> Appraisal(string? id, string? employee, string? employeeName,
        string? appraisalCycle, string? appraisalTemplate, bool refresh = false)
    {
        ViewBag.IdFilter = id; ViewBag.EmployeeFilter = employee; ViewBag.EmployeeNameFilter = employeeName;
        ViewBag.AppraisalCycleFilter = appraisalCycle; ViewBag.AppraisalTemplateFilter = appraisalTemplate;
        try
        {
            if (refresh) _performanceData.Invalidate();
            return View((await _performanceData.ListAsync("Appraisal")).Select(MapErpAppraisal).Where(row =>
                PerformanceContains(row.ErpNextId, id) && PerformanceContains(row.Employee, employee)
                && PerformanceContains(row.EmployeeName, employeeName) && PerformanceContains(row.AppraisalCycle, appraisalCycle)
                && PerformanceContains(row.AppraisalTemplate, appraisalTemplate)).ToList());
        }
        catch (Exception ex) { return PerformanceDataError(ex); }
    }

    [HttpGet]
    public async Task<ActionResult> AppraisalDetails(string id)
    {
        try
        {
            var model = MapErpAppraisal(await _performanceData.DocumentAsync("Appraisal", id));
            await LoadAppraisalDetailDropdownsAsync();
            return View(model);
        }
        catch (Exception ex) { return PerformanceDataError(ex); }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<ActionResult> CreateAppraisal(Appraisal model, string[] KraNames, string[] KraWeightages,
        string[] KraGoalCompletions, string[] KraGoalScores, string[] RatingCriteria, string[] RatingWeightages, string[] RatingValues)
    {
        try
        {
            BindAppraisalChildRows(model, KraNames, KraWeightages, KraGoalCompletions, KraGoalScores, RatingCriteria, RatingWeightages, RatingValues);
            await PrepareDirectAppraisalAsync(model);
            var payload = BuildAppraisalPayload(model);
            payload["naming_series"] = "HR-APR-.YYYY.-";
            var response = await _erpNextService.PostAsync("/api/resource/Appraisal", payload);
            _performanceData.Invalidate();
            TempData["Success"] = "Appraisal created in ERPNext.";
            return RedirectToAction(nameof(AppraisalDetails), new { id = PerformanceCreatedName(response) });
        }
        catch (Exception ex) { TempData["ErpNextError"] = ShortErpNextError(ex.Message); return RedirectToAction(nameof(CreateAppraisal)); }
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<ActionResult> UpdateAppraisal(Appraisal model, string[] KraNames, string[] KraWeightages,
        string[] KraGoalCompletions, string[] KraGoalScores, string[] RatingCriteria, string[] RatingWeightages, string[] RatingValues)
    {
        var id = model.ErpNextId;
        try
        {
            var current = MapErpAppraisal(await _performanceData.DocumentAsync("Appraisal", id, fresh: true));
            if (current.DocStatus != 0) throw new InvalidOperationException("Only draft appraisals can be edited.");
            model.Employee = current.Employee;
            model.AppraisalCycle = current.AppraisalCycle;
            BindAppraisalChildRows(model, KraNames, KraWeightages, KraGoalCompletions, KraGoalScores, RatingCriteria, RatingWeightages, RatingValues);
            await PrepareDirectAppraisalAsync(model);
            await _erpNextService.PutAsync("/api/resource/Appraisal/" + Uri.EscapeDataString(id), BuildAppraisalPayload(model));
            _performanceData.Invalidate();
            TempData["Success"] = "Appraisal saved in ERPNext.";
        }
        catch (Exception ex) { TempData["ErpNextError"] = ShortErpNextError(ex.Message); }
        return RedirectToAction(nameof(AppraisalDetails), new { id });
    }

    private async Task PrepareDirectAppraisalAsync(Appraisal model)
    {
        if (string.IsNullOrWhiteSpace(model.Employee) || string.IsNullOrWhiteSpace(model.AppraisalCycle))
            throw new InvalidOperationException("Employee and appraisal cycle are required.");
        var cycle = await _performanceData.DocumentAsync("Appraisal Cycle", model.AppraisalCycle, fresh: true);
        var employee = await _performanceData.DocumentAsync("Employee", model.Employee, fresh: true);
        model.Company = employee.Value<string>("company") ?? "";
        model.StartDate = cycle.Value<DateTime?>("start_date");
        model.EndDate = cycle.Value<DateTime?>("end_date");
        model.RateGoalsManually = string.Equals(cycle.Value<string>("kra_evaluation_method"), "Manual Rating", StringComparison.OrdinalIgnoreCase);
        var template = (cycle["appraisees"] as JArray)?.FirstOrDefault(row => row.Value<string>("employee") == model.Employee)?.Value<string>("appraisal_template");
        if (!string.IsNullOrWhiteSpace(template)) model.AppraisalTemplate = template;
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<ActionResult> SubmitAppraisal(string id) => ChangePerformanceStatusAsync("Appraisal", id, false, nameof(AppraisalDetails));

    [HttpPost, ValidateAntiForgeryToken]
    public Task<ActionResult> CancelAppraisal(string id) => ChangePerformanceStatusAsync("Appraisal", id, true, nameof(AppraisalDetails));

    private async Task<ActionResult> ChangePerformanceStatusAsync(string doctype, string id, bool cancel, string detailAction)
    {
        try
        {
            var current = await _performanceData.DocumentAsync(doctype, id, fresh: true);
            RequirePerformanceStatus(current, cancel ? 1 : 0, cancel ? "Only submitted documents can be cancelled." : "Only drafts can be submitted.");
            if (cancel)
                await _erpNextService.PostMethodAsync("/api/method/frappe.client.cancel", new { doctype, name = id });
            else
                await _erpNextService.PostMethodAsync("/api/method/frappe.client.submit", new { doc = current });
            _performanceData.Invalidate();
            TempData["Success"] = cancel ? "Cancelled in ERPNext." : "Submitted in ERPNext.";
        }
        catch (Exception ex) { TempData["ErpNextError"] = ShortErpNextError(ex.Message); }
        return RedirectToAction(detailAction, new { id });
    }

    private static void RequirePerformanceStatus(JObject doc, int expected, string error)
    {
        if (doc.Value<int?>("docstatus") != expected) throw new InvalidOperationException(error);
    }

    private static string PerformanceCreatedName(string response) => PerformanceErpNextData.Document(response).Value<string>("name")
        is { Length: > 0 } name ? name : throw new InvalidOperationException("ERPNext did not return the created document ID.");
}
