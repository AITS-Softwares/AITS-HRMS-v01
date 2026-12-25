using System.Globalization;
using Erp_Aits.Models;
using Newtonsoft.Json.Linq;
using static Erp_Aits.Services.ErpNextListReader;

namespace Erp_Aits.Services;

public sealed class ErpNextWorkspaceOverview(Func<string, Task<string>> get)
{
    private readonly ErpNextListReader _reader = new(get);
    private static string Day(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static DateTime WeekStart(DateTime today) => today.Date.AddDays(-((int)today.DayOfWeek + 6) % 7);

    public async Task<RecruitmentDashboardViewModel> RecruitmentAsync()
    {
        var start = WeekStart(DateTime.Today);
        var openings = _reader.ReadAsync("Job Opening", "[\"name\",\"status\"]", Filters(("status", "=", "Open")));
        var applicants = _reader.ReadAsync("Job Applicant", "[\"name\",\"applicant_name\",\"status\"]");
        var offers = _reader.ReadAsync("Job Offer", "[\"name\",\"status\"]", Filters(("status", "=", "Accepted"), ("docstatus", "!=", 2)));
        // All fields allow installations using either interview_round or interview_type.
        var interviews = _reader.ReadAsync("Interview", "[\"*\"]", Filters(("scheduled_on", ">=", Day(start)),
            ("scheduled_on", "<", Day(start.AddDays(7))), ("docstatus", "!=", 2)));
        await Task.WhenAll(openings, applicants, offers, interviews);
        var candidates = (await applicants).ToDictionary(row => row.Value<string>("name")!,
            row => row.Value<string>("applicant_name") ?? row.Value<string>("name")!, StringComparer.Ordinal);
        return new RecruitmentDashboardViewModel
        {
            JobOpeningOpenCount = (await openings).Count,
            JobApplicantOpenCount = (await applicants).Count(row => row.Value<string>("status") == "Open"),
            JobOfferAcceptedCount = (await offers).Count,
            InterviewsThisWeek = (await interviews).Select(row => new InterviewThisWeekRow
            {
                CandidateName = candidates.GetValueOrDefault(row.Value<string>("job_applicant") ?? "")
                    ?? row.Value<string>("job_applicant") ?? "Applicant",
                JobOpening = row.Value<string>("job_opening") ?? "",
                InterviewRound = row.Value<string>("interview_round") ?? row.Value<string>("interview_type") ?? "",
                InterviewDate = row.Value<DateTime?>("scheduled_on")
                    ?? throw new InvalidOperationException("Missing interview date."),
                Status = row.Value<string>("status") ?? ""
            }).OrderBy(row => row.InterviewDate).ThenBy(row => row.CandidateName).ToList()
        };
    }

    public async Task<EmployeeLifecycleOverview> LifecycleAsync()
    {
        var today = DateTime.Today;
        var model = new EmployeeLifecycleOverview
        {
            MonthStart = new DateTime(today.Year, today.Month, 1),
            WeekStart = WeekStart(today)
        };
        model.MonthEnd = model.MonthStart.AddMonths(1).AddDays(-1);
        model.WeekEnd = model.WeekStart.AddDays(6);
        // Each section can fail independently without turning an outage into a zero.
        async Task<JArray?> Read(string type, string fields, JArray filters)
        {
            try { return await _reader.ReadAsync(type, fields, filters); }
            catch { model.HasFailures = true; return null; }
        }
        List<LifecycleEntry>? Map(JArray? rows, string label, string date, string status)
        {
            try { return Entries(rows, label, date, status); }
            catch { model.HasFailures = true; return null; }
        }
        var boarding = await Read("Employee Onboarding", "[\"name\"]",
            Filters(("boarding_status", "!=", "Completed"), ("docstatus", "!=", 2)));
        model.PendingOnboarding = boarding?.Count;
        var grievances = await Read("Employee Grievance", "[\"name\"]", Filters(("status", "=", "Open"), ("docstatus", "!=", 2)));
        model.OpenGrievances = grievances?.Count;
        var separation = await Read("Employee Separation", "[\"name\"]",
            Filters(("boarding_status", "!=", "Completed"), ("docstatus", "!=", 2)));
        model.PendingSeparation = separation?.Count;
        var hires = await Read("Employee", "[\"name\",\"employee_name\",\"date_of_joining\",\"status\"]",
            Filters(("date_of_joining", ">=", Day(model.MonthStart)), ("date_of_joining", "<=", Day(model.MonthEnd))));
        model.NewHires = Map(hires, "employee_name", "date_of_joining", "status");
        var exits = await Read("Employee", "[\"name\",\"employee_name\",\"relieving_date\",\"status\"]",
            Filters(("relieving_date", ">=", Day(model.MonthStart)), ("relieving_date", "<=", Day(model.MonthEnd))));
        model.Exits = Map(exits, "employee_name", "relieving_date", "status");
        var training = await Read("Training Event", "[\"name\",\"event_name\",\"start_time\",\"event_status\"]",
            Filters(("start_time", ">=", Day(model.WeekStart)), ("start_time", "<", Day(model.WeekEnd.AddDays(1))), ("docstatus", "!=", 2)));
        model.Training = Map(training, "event_name", "start_time", "event_status");
        return model;
    }

    public async Task<List<LifecycleEntry>> PeriodAsync(string section, DateTime from, DateTime to)
    {
        var (doctype, label, date, status) = section switch
        {
            "hires" => ("Employee", "employee_name", "date_of_joining", "status"),
            "exits" => ("Employee", "employee_name", "relieving_date", "status"),
            "training" => ("Training Event", "event_name", "start_time", "event_status"),
            _ => throw new ArgumentException("Unknown lifecycle section.")
        };
        var filters = Filters((date, ">=", Day(from)), (date, "<", Day(to.AddDays(1))));
        if (section == "training") filters.Add(new JArray("docstatus", "!=", 2));
        var fields = Newtonsoft.Json.JsonConvert.SerializeObject(new[] { "name", label, date, status });
        return Entries(await _reader.ReadAsync(doctype, fields, filters), label, date, status)!;
    }

    private static List<LifecycleEntry>? Entries(JArray? rows, string label, string date, string status) =>
        rows?.Select(row => new LifecycleEntry(row.Value<string>(label) ?? row.Value<string>("name")!,
            row.Value<DateTime?>(date) ?? throw new InvalidOperationException("Missing lifecycle date."),
            row.Value<string>(status) ?? "")).OrderBy(row => row.Date).ThenBy(row => row.Name).ToList();
}
