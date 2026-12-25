using System.Reflection;
using System.Runtime.CompilerServices;
using Erp_Aits.Controllers;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Newtonsoft.Json.Linq;

var passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAILED: " + name);
    Console.WriteLine("PASS: " + name);
    passed++;
}
async Task Throws(Func<Task> action, string name)
{
    try { await action(); }
    catch (InvalidOperationException) { Check(true, name); return; }
    throw new Exception("FAILED: " + name);
}
string ListResponse(IEnumerable<JObject> rows) => new JObject { ["data"] = new JArray(rows) }.ToString();

var requests = new List<string>();
var paged = new EmployeeMasterConnection(url =>
{
    requests.Add(Uri.UnescapeDataString(url));
    var start = url.Contains("limit_start=500") ? 500 : 0;
    return Task.FromResult(ListResponse(Enumerable.Range(start, start == 0 ? 500 : 2)
        .Select(i => new JObject { ["name"] = "Department " + i, ["company"] = "Company A" })));
});
var options = await paged.LoadOptionsAsync("Department");
Check(options.Count == 502 && requests.Count == 2, "Master lists paginate beyond 500 records");
Check(requests.All(url => url.Contains("name asc")) && requests[0].Contains("company"), "Stable ordering and department ownership requested");
Check(options.Last!["company"]!.ToString() == "Company A", "Department ownership retained");
string? filteredOptionsUrl = null;
await new EmployeeMasterConnection(url =>
{
    filteredOptionsUrl = Uri.UnescapeDataString(url);
    return Task.FromResult("{\"data\":[]}");
}).LoadOptionsAsync("Department", filterField: "company", filterValue: "Company A");
Check(filteredOptionsUrl!.Contains("filters=[[\"company\",\"=\",\"Company A\"]]"), "Tenant company filter is sent to ERPNext");
await Throws(() => new EmployeeMasterConnection(_ => Task.FromResult("{\"data\":[]}"))
    .LoadOptionsAsync("Company", filterField: "name", filterValue: null), "Missing tenant mapping cannot fall back to an unfiltered list");
string? employeeOptionsUrl = null;
var employees = await new EmployeeMasterConnection(url =>
{
    employeeOptionsUrl = Uri.UnescapeDataString(url);
    return Task.FromResult("{\"data\":[{\"name\":\"EMP-001\",\"employee_name\":\"Example Employee\"}]}");
}).LoadOptionsAsync("Employee", new[] { "name", "employee_name", "reports_to", "user_id" });
Check(employeeOptionsUrl!.Contains("employee_name") && employeeOptionsUrl.Contains("reports_to"), "Reports To requests employee display and link fields");
Check(employees[0]["name"]!.ToString() == "EMP-001" && employees[0]["employee_name"]!.ToString() == "Example Employee", "Reports To keeps employee ID and display name separately");
await Throws(() => new EmployeeMasterConnection(_ => Task.FromResult("{}" )).LoadOptionsAsync("Company"), "Malformed list is an error, not an empty list");
await Throws(() => new EmployeeMasterConnection(_ => throw new InvalidOperationException("offline")).LoadOptionsAsync("Branch"), "Failed master request is observable");
var repeatedPage = ListResponse(Enumerable.Range(0, 500).Select(i => new JObject { ["name"] = "Row " + i }));
await Throws(() => new EmployeeMasterConnection(_ => Task.FromResult(repeatedPage)).LoadOptionsAsync("Designation"), "Repeated pages cannot loop indefinitely");
Check((await new EmployeeMasterConnection(_ => Task.FromResult("{\"data\":[]}")).LoadOptionsAsync("Company")).Count == 0, "A genuinely empty list remains empty");

Employee Employee(string department = "Department A") => new()
{
    Company = "Company A", Department = department, Designation = "Engineer", Branch = "Main / East"
};
var linkRequests = new List<string>();
EmployeeMasterConnection Links(string departmentCompany = "Company A", bool disabled = false) => new(url =>
{
    linkRequests.Add(url);
    var name = Uri.UnescapeDataString(url[(url.LastIndexOf('/') + 1)..]);
    var doc = new JObject { ["name"] = name };
    if (url.Contains("/Department/")) doc["company"] = departmentCompany;
    if (disabled && url.Contains("/Designation/")) doc["disabled"] = 1;
    return Task.FromResult(new JObject { ["data"] = doc }.ToString());
});
Check((await Links().ValidateAsync(Employee())).Count == 0, "Valid four-master selection accepted");
Check(linkRequests.Any(url => url.Contains("Main%20%2F%20East")), "Document names are URL encoded");
Check((await Links("Company B").ValidateAsync(Employee())).ContainsKey("Department"), "Cross-company department rejected");
Check((await Links(disabled: true).ValidateAsync(Employee())).ContainsKey("Designation"), "Disabled master rejected");
Check((await Links().ValidateAsync(new Employee { Company = "" })).ContainsKey("Company"), "Company required on server");
Check((await Links().ValidateAsync(new Employee { Company = "Company A", Department = "", Designation = "", Branch = "" })).Count == 0, "Optional links may be cleared");
await Throws(() => new EmployeeMasterConnection(_ => throw new InvalidOperationException("offline")).ValidateAsync(Employee()), "Unverified links cannot pass validation");
await Throws(() => new EmployeeMasterConnection(_ => Task.FromResult("{}" )).ValidateAsync(Employee()), "Missing document response cannot pass validation");
Check((await new EmployeeMasterConnection(_ => Task.FromResult("{\"data\":{\"name\":\"Different\"}}")).ValidateAsync(Employee())).Count == 4, "Wrong document identities rejected");

// Exercise the actual shared ERPNext mapper without constructing database services.
var controller = RuntimeHelpers.GetUninitializedObject(typeof(HRController));
var mapper = typeof(HRController).GetMethod("MapEmployeeFromErpNext", BindingFlags.NonPublic | BindingFlags.Instance)!;
var document = JObject.Parse("""
{
  "name":"EMP-TEST", "employee_name":"Test Employee", "company":"Company A",
  "department":"Department A", "designation":"Engineer", "branch":null,
  "default_shift":"Day", "expense_approver":"approver@example.test",
  "payroll_cost_center":"Main", "pan_number":"TEST-PAN",
  "education":[{"school_univ":"Test School","qualification":"Degree"}],
  "external_work_history":[{"company_name":"Previous Company"}],
  "internal_work_history":[{"branch":"Old Branch","department":"Previous Department"}]
}
""");
var mapped = (Employee)mapper.Invoke(controller, new object[] { document })!;
Check(mapped.Company == "Company A" && mapped.Department == "Department A" && mapped.Designation == "Engineer", "Shared mapper retains master links");
Check(string.IsNullOrEmpty(mapped.Branch), "Explicitly cleared ERPNext branch remains clear");
Check(mapped.DefaultShift == "Day" && mapped.ExpenseApprover == "approver@example.test" && mapped.PayrollCostCenter == "Main" && mapped.PanNumber == "TEST-PAN", "Shared mapper retains fields omitted by old manual sync");
Check(mapped.EducationRows.Count == 1 && mapped.ExternalWorkHistoryRows.Count == 1 && mapped.InternalWorkHistoryRows.Count == 1, "Shared mapper retains all three child tables");
var writes = new List<string>();
Check(((List<string>)MappedCompanyOptionsFilter.Restrict(new List<string> { "Other Company", "Old Company" }, "ERP Company")!)
    .SequenceEqual(new[] { "ERP Company" }), "HR company choices contain only the company configured for ERPNext");
var attendanceDoc = JObject.Parse("""{"name":"ATT-1","employee":"EMP-1","company":"ERP Company","docstatus":0}""");
var attendanceSubmission = new AttendanceSubmission(url => Task.FromResult(url.Contains("/Employee/")
    ? """{"data":{"name":"EMP-1","company":"ERP Company"}}"""
    : new JObject { ["data"] = attendanceDoc }.ToString()), (url, payload) =>
{
    writes.Add(url);
    if (url.EndsWith("submit")) attendanceDoc["docstatus"] = 1;
    return Task.FromResult(new JObject { ["data"] = attendanceDoc }.ToString());
});
var attendancePayload = JObject.Parse("""{"employee":"EMP-1","company":"ERP Company"}""");
var submittedAttendance = await attendanceSubmission.CreateAsync(attendancePayload, "ERP Company");
Check(submittedAttendance.Value<int>("docstatus") == 1 && writes.Count == 2 && writes[1].EndsWith("frappe.client.submit"),
    "Attendance marking submits through ERPNext and verifies the saved submitted status");
try { await attendanceSubmission.CreateAsync(attendancePayload, "Other Company"); throw new Exception("Cross-company attendance accepted"); }
catch (InvalidOperationException) { Check(writes.Count == 2, "Cross-company attendance is rejected before a write"); }
try { new AttendanceService("unused").GetAllAttendance(); throw new Exception("Unscoped SQL attendance accepted"); }
catch (InvalidOperationException) { Check(true, "Attendance list requires company scope before opening SQL"); }
var checkinRequests = new List<string>();
var checkins = await new CompanyCheckinReader(url =>
{
    checkinRequests.Add(Uri.UnescapeDataString(url));
    if (!url.Contains("limit_start=0")) return Task.FromResult("{\"data\":[]}");
    return Task.FromResult(url.Contains("Employee%20Checkin")
        ? """{"data":[{"name":"CHECK-1","employee":"EMP-1"}]}"""
        : """{"data":[{"name":"EMP-1","company":"ERP Company"}]}""");
}).ReadAsync("ERP Company");
Check(checkins.Count == 1 && checkinRequests[0].Contains("ERP Company")
    && checkinRequests.Where(url => url.Contains("Employee Checkin")).All(url => url.Contains("EMP-1") && url.Contains("\"in\"")),
    "Check-ins are requested only for employees from the mapped company");
try
{
    await new CompanyCheckinReader(url => Task.FromResult(!url.Contains("limit_start=0") ? "{\"data\":[]}" : url.Contains("Employee%20Checkin")
        ? """{"data":[{"name":"CHECK-X","employee":"OTHER-EMP"}]}"""
        : url.Contains("limit_start=0") ? """{"data":[{"name":"EMP-1","company":"ERP Company"}]}""" : "{\"data\":[]}"
    )).ReadAsync("ERP Company");
    throw new Exception("Foreign check-in accepted");
}
catch (InvalidOperationException) { Check(true, "A foreign employee's check-in is rejected rather than displayed"); }
Console.WriteLine($"{passed} checks passed. No live connections or employee writes performed.");
