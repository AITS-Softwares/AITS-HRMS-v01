using System.Globalization;
using Erp_Aits.Controllers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class ErpNextDashboardData(Func<string, Task<string>> get)
{
    public async Task<HrmDashboardViewModel> ReadAsync()
    {
        var today = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var employees = ReadAllAsync("Employee", ["name", "employee_name", "department", "status", "creation"]);
        var attendance = ReadAllAsync("Attendance", ["name", "status", "late_entry"],
            Filters(("attendance_date", "=", today), ("docstatus", "!=", 2)));
        var departments = CountAsync("Department", Filters(("disabled", "=", 0)));
        var shifts = CountAsync("Shift Type");
        var openings = CountAsync("Job Opening", Filters(("status", "=", "Open")));
        var applicants = CountAsync("Job Applicant", Filters(("status", "in", new JArray("Open", "Pending"))));
        var offers = CountAsync("Job Offer", Filters(("status", "=", "Accepted"), ("docstatus", "!=", 2)));
        var pendingLeaves = CountAsync("Leave Application", Filters(("status", "in", new JArray("Open", "Pending")), ("docstatus", "!=", 2)));
        var pendingExpenses = CountAsync("Expense Claim", Filters(("approval_status", "in", new JArray("Draft", "Open", "Pending")), ("docstatus", "!=", 2)));
        var upcomingLeaves = ListAsync("Leave Application", ["employee_name", "employee", "leave_type", "from_date", "to_date", "status"],
            Filters(("from_date", ">=", today), ("status", "not in", new JArray("Cancelled", "Rejected")), ("docstatus", "!=", 2)),
            "from_date asc,name asc", 5);
        var recentApplicants = ListAsync("Job Applicant", ["name", "applicant_name", "creation"], order: "creation desc,name desc", size: 8);
        var recentLeaves = ListAsync("Leave Application", ["name", "employee_name", "employee", "creation"], order: "creation desc,name desc", size: 8);
        var recentExpenses = ListAsync("Expense Claim", ["name", "employee_name", "employee", "creation"], order: "creation desc,name desc", size: 8);

        // Independent requests run together. Publish only a complete snapshot;
        // a failed read must not appear as a successful zero-valued metric.
        await Task.WhenAll(employees, attendance, departments, shifts, openings, applicants,
            offers, pendingLeaves, pendingExpenses, upcomingLeaves, recentApplicants, recentLeaves, recentExpenses);

        var people = await employees;
        var dailyAttendance = await attendance;
        var dashboard = new HrmDashboardViewModel
        {
            TotalEmployees = people.Count,
            ActiveEmployees = people.Count(row => row.Value<string>("status") == "Active"),
            ActiveDepartments = await departments,
            ActiveShiftTypes = await shifts,
            PresentToday = dailyAttendance.Count(row => row.Value<string>("status") == "Present"),
            AbsentToday = dailyAttendance.Count(row => row.Value<string>("status") == "Absent"),
            LateToday = dailyAttendance.Count(row => row.Value<int?>("late_entry") == 1),
            OpenJobOpenings = await openings,
            OpenApplicants = await applicants,
            AcceptedOffers = await offers,
            PendingLeaves = await pendingLeaves,
            PendingExpenses = await pendingExpenses,
            Departments = people.GroupBy(row => Text(row, "department", "Unassigned"))
                .Select(group => new HrmDepartmentSnapshot { Name = group.Key, Count = group.Count() })
                .OrderByDescending(row => row.Count).ThenBy(row => row.Name).Take(6).ToList(),
            UpcomingLeaves = (await upcomingLeaves).Select(row => new HrmUpcomingLeave
            {
                EmployeeName = Text(row, "employee_name", Text(row, "employee", "Employee")),
                LeaveType = Text(row, "leave_type", "Leave"),
                FromDate = row.Value<DateTime?>("from_date"),
                ToDate = row.Value<DateTime?>("to_date"),
                Status = Text(row, "status", "Open")
            }).ToList()
        };
        dashboard.AttendanceRate = dashboard.ActiveEmployees > 0
            ? Math.Min(100, (int)Math.Round(dashboard.PresentToday * 100.0 / dashboard.ActiveEmployees)) : 0;
        dashboard.Activities = Activities(people, "Employee", "Employee added", "employee_name", "fa-user-plus", "teal")
            .Concat(Activities(await recentApplicants, "Recruitment", "Application received", "applicant_name", "fa-user-check", "violet"))
            .Concat(Activities(await recentLeaves, "Leave", "Leave request created", "employee_name", "fa-calendar-check", "amber"))
            .Concat(Activities(await recentExpenses, "Expense", "Expense claim created", "employee_name", "fa-receipt", "blue"))
            .OrderByDescending(row => row.Date).ThenBy(row => row.Detail).Take(8).ToList();
        dashboard.IsLive = true;
        dashboard.LastUpdatedUtc = DateTime.UtcNow;
        return dashboard;
    }

    internal async Task<int> CountAsync(string doctype, JArray? filters = null)
    {
        var rows = await ListAsync(doctype, ["count(name) as total"], filters, "", 1);
        var total = rows.Count == 1 ? rows[0]["total"] : null;
        if (total?.Type != JTokenType.Integer || total.Value<int>() < 0)
            throw new InvalidOperationException("Invalid dashboard count for " + doctype);
        return total.Value<int>();
    }

    private async Task<JArray> ReadAllAsync(string doctype, string[] fields, JArray? filters = null)
    {
        var result = new JArray();
        for (var start = 0; ; start += 500)
        {
            var page = await ListAsync(doctype, fields, filters, "name asc", 500, start);
            foreach (var row in page) result.Add(row);
            if (page.Count < 500) return result;
        }
    }

    private async Task<JArray> ListAsync(string doctype, string[] fields, JArray? filters = null,
        string order = "name asc", int size = 500, int start = 0)
    {
        var url = "/api/resource/" + Uri.EscapeDataString(doctype)
            + "?fields=" + Uri.EscapeDataString(JsonConvert.SerializeObject(fields))
            + "&filters=" + Uri.EscapeDataString((filters ?? new JArray()).ToString(Formatting.None))
            + "&order_by=" + Uri.EscapeDataString(order)
            + "&limit_page_length=" + size + "&limit_start=" + start;
        return JObject.Parse(await get(url))["data"] as JArray
            ?? throw new InvalidOperationException("Missing dashboard records for " + doctype);
    }

    private static JArray Filters(params (string Field, string Operator, object Value)[] filters) =>
        new(filters.Select(filter => new JArray(filter.Field, filter.Operator, filter.Value)));

    private static string Text(JToken row, string field, string fallback) =>
        string.IsNullOrWhiteSpace(row.Value<string>(field)) ? fallback : row.Value<string>(field)!;

    private static IEnumerable<HrmActivity> Activities(JArray rows, string type, string title,
        string detail, string icon, string theme) => rows.Select(row => new HrmActivity
        {
            Type = type, Title = title, Detail = Text(row, detail, Text(row, "employee", Text(row, "name", type))),
            Date = row.Value<DateTime?>("creation") ?? throw new InvalidOperationException("Missing activity creation date."),
            Icon = icon, Theme = theme
        });
}
