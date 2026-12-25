using System.Net;
using System.Text.RegularExpressions;
using Erp_Aits.Infrastructure.ErpNext;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Services;

public sealed class PayrollEntryListReader(Func<string, Task<string>> get)
{
    private static readonly HashSet<string> OptionalFields = new(StringComparer.Ordinal)
    {
        "workflow_state", "salary_slips_created", "salary_slips_submitted", "error_message"
    };

    public async Task<JArray> ReadAsync()
    {
        var fields = new List<string> { "name", "posting_date", "company", "payroll_frequency",
            "start_date", "end_date", "status", "docstatus", "number_of_employees", "modified",
            "workflow_state", "salary_slips_created", "salary_slips_submitted", "error_message" };
        while (true)
        {
            try
            {
                return await new ErpNextListReader(get).ReadAsync("Payroll Entry", JsonConvert.SerializeObject(fields));
            }
            catch (ErpNextApiException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.ExpectationFailed)
            {
                // A workflow field only exists after a workflow is configured on a site.
                // Drop only an explicitly rejected optional field; never hide permission,
                // connectivity, required-field or tenant-boundary errors.
                var rejected = Regex.Match(ex.Message,
                    @"Field not permitted in query:\s*[`'""\[]?(?<field>[a-zA-Z_][a-zA-Z0-9_]*)",
                    RegexOptions.IgnoreCase);
                var field = rejected.Groups["field"].Value;
                if (!rejected.Success || !OptionalFields.Contains(field) || !fields.Remove(field)) throw;
            }
        }
    }
}
