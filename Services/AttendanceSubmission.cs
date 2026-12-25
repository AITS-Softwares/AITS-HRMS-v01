using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class AttendanceSubmission(Func<string, Task<string>> get, Func<string, object, Task<string>> post)
{
    public async Task<JObject> CreateAsync(JObject payload, string company)
    {
        if (string.IsNullOrWhiteSpace(company) || payload.Value<string>("company") != company)
            throw new InvalidOperationException("Select the mapped company for attendance.");
        var employee = payload.Value<string>("employee");
        if (string.IsNullOrWhiteSpace(employee)) throw new InvalidOperationException("Select an employee.");
        var person = JObject.Parse(await get("/api/resource/Employee/" + Uri.EscapeDataString(employee)))["data"];
        if (person?.Value<string>("name") != employee || person.Value<string>("company") != company)
            throw new InvalidOperationException("The employee does not belong to the mapped company.");
        var draftPayload = (JObject)payload.DeepClone();
        draftPayload["docstatus"] = 0;
        var draft = JObject.Parse(await post("/api/resource/Attendance", draftPayload))["data"] as JObject
            ?? throw new InvalidOperationException("ERPNext did not return the created attendance.");
        var name = draft.Value<string>("name");
        if (string.IsNullOrWhiteSpace(name) || draft.Value<string>("employee") != employee || draft.Value<string>("company") != company)
            throw new InvalidOperationException("ERPNext returned an invalid attendance record.");
        try
        {
            await post("/api/method/frappe.client.submit", new { doc = draft });
            var saved = JObject.Parse(await get("/api/resource/Attendance/" + Uri.EscapeDataString(name)))["data"] as JObject;
            if (saved?.Value<int?>("docstatus") != 1 || saved.Value<string>("employee") != employee || saved.Value<string>("company") != company)
                throw new InvalidOperationException("ERPNext has not confirmed submitted attendance.");
            return saved;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Attendance {name} was created, but submission could not be confirmed. Check that record in ERPNext before retrying. {ex.Message}", ex);
        }
    }
}
