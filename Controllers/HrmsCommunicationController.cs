using System.Net;
using Erp_Aits.Models;
using Erp_Aits.Services;
using Microsoft.AspNetCore.Mvc;
using Newtonsoft.Json.Linq;

namespace Erp_Aits.Controllers;

[Route("HR/Communication")]
public sealed class HrmsCommunicationController(ErpNextService erp, WorkflowAppAccess access, ILogger<HrmsCommunicationController> logger) : Controller
{
    private static readonly HashSet<string> AllowedDocTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Employee", "Salary Slip", "Leave Application", "Expense Claim", "Interview", "Job Applicant"
    };

    [HttpGet("")]
    public IActionResult Index() => RedirectToAction("Index", "HR");

    [HttpPost("SendEmail")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendEmail(HrmsEmailRequest request)
    {
        try
        {
            var actor = await access.GetAsync(HttpContext);
            if (!AllowedDocTypes.Contains(request.DocType) || string.IsNullOrWhiteSpace(request.DocumentName))
                throw new InvalidOperationException("Choose a supported HRMS record before sending an email.");
            if (string.IsNullOrWhiteSpace(request.Recipient) || !request.Recipient.Contains('@'))
                throw new InvalidOperationException("Enter a valid recipient email address.");
            if (string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Message))
                throw new InvalidOperationException("Subject and message are required.");

            // Verify that the reference exists in ERPNext before asking its native
            // Communication service to send and log the email against that record.
            var documentResponse = JObject.Parse(await erp.GetAsync($"/api/resource/{Uri.EscapeDataString(request.DocType)}/{Uri.EscapeDataString(request.DocumentName)}"));
            var document = documentResponse["data"] as JObject ?? throw new InvalidOperationException("The HR record could not be found in ERPNext.");
            var isHr = actor.IsAdmin || actor.Role == "Manager" || actor.Roles.Contains("HR User") || actor.Roles.Contains("HR Manager");
            var currentCompany = HttpContext.Session.GetString("CompanyName");
            var recordCompany = document.Value<string>("company");
            if (!string.IsNullOrWhiteSpace(recordCompany) && !string.IsNullOrWhiteSpace(currentCompany)
                && !string.Equals(recordCompany, currentCompany, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This record belongs to a different company.");
            if (!isHr)
            {
                if (request.DocType is "Interview" or "Job Applicant")
                    throw new InvalidOperationException("Recruitment emails can only be sent by HR or company administrators.");
                var employeeId = request.DocType == "Employee" ? document.Value<string>("name") : document.Value<string>("employee");
                if (string.IsNullOrWhiteSpace(employeeId) || !string.Equals(employeeId, actor.Employee, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("You can only email your own employee, leave, expense, or salary-slip record.");
                var employeeResponse = JObject.Parse(await erp.GetAsync($"/api/resource/Employee/{Uri.EscapeDataString(employeeId)}?fields=[%22user_id%22,%22company_email%22,%22personal_email%22,%22prefered_contact_email%22,%22preferred_email%22]"));
                var employee = employeeResponse["data"] as JObject;
                var allowedRecipients = new[] { "user_id", "company_email", "personal_email", "prefered_contact_email", "preferred_email" }
                    .Select(field => employee?.Value<string>(field))
                    .Where(email => !string.IsNullOrWhiteSpace(email));
                if (!allowedRecipients.Contains(request.Recipient.Trim(), StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException("You can only email an address associated with your employee record.");
            }
            var form = new Dictionary<string, string>
            {
                ["doctype"] = request.DocType,
                ["name"] = request.DocumentName,
                ["recipients"] = request.Recipient.Trim(),
                ["subject"] = request.Subject.Trim(),
                ["content"] = $"<div>{WebUtility.HtmlEncode(request.Message).Replace("\r\n", "<br>").Replace("\n", "<br>")}</div>",
                ["communication_medium"] = "Email",
                ["send_email"] = "1"
            };
            await erp.PostFormUrlEncodedAsync("/api/method/frappe.core.doctype.communication.email.make", form);
            TempData["Success"] = "Email sent through ERPNext and recorded on the HR document.";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "HRMS email could not be sent for {DocType}/{DocumentName}.", request.DocType, request.DocumentName);
            TempData["ErpNextError"] = ex.Message;
        }

        return Url.IsLocalUrl(request.ReturnUrl) ? LocalRedirect(request.ReturnUrl) : RedirectToAction(nameof(Index));
    }

    [HttpPost("SendWhatsApp")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendWhatsApp(HrmsEmailRequest request)
    {
        try
        {
            var actor = await access.GetAsync(HttpContext);
            if (!AllowedDocTypes.Contains(request.DocType) || string.IsNullOrWhiteSpace(request.DocumentName))
                throw new InvalidOperationException("Choose a supported HRMS record before sending a WhatsApp message.");
            if (string.IsNullOrWhiteSpace(request.Message)) throw new InvalidOperationException("Enter a message before sending.");
            var phoneDigits = new string((request.PhoneNumber ?? "").Where(char.IsDigit).ToArray());
            if (phoneDigits.Length is < 10 or > 15) throw new InvalidOperationException("Enter a valid WhatsApp number with its country code.");

            var response = JObject.Parse(await erp.GetAsync($"/api/resource/{Uri.EscapeDataString(request.DocType)}/{Uri.EscapeDataString(request.DocumentName)}"));
            var document = response["data"] as JObject ?? throw new InvalidOperationException("The HR record could not be found in ERPNext.");
            var currentCompany = HttpContext.Session.GetString("CompanyName");
            var recordCompany = document.Value<string>("company");
            if (!string.IsNullOrWhiteSpace(recordCompany) && !string.IsNullOrWhiteSpace(currentCompany)
                && !string.Equals(recordCompany, currentCompany, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("This record belongs to a different company.");

            var isHr = actor.IsAdmin || actor.Role == "Manager" || actor.Roles.Contains("HR User") || actor.Roles.Contains("HR Manager");
            if (!isHr)
            {
                if (request.DocType is "Interview" or "Job Applicant")
                    throw new InvalidOperationException("Recruitment messages can only be sent by HR or company administrators.");
                var employeeId = request.DocType == "Employee" ? document.Value<string>("name") : document.Value<string>("employee");
                if (string.IsNullOrWhiteSpace(employeeId) || !string.Equals(employeeId, actor.Employee, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("You can only message your own employee, leave, expense, or salary-slip record.");
                var employeeResponse = JObject.Parse(await erp.GetAsync($"/api/resource/Employee/{Uri.EscapeDataString(employeeId)}?fields=[%22cell_number%22,%22mobile_no%22,%22phone%22]"));
                var employee = employeeResponse["data"] as JObject;
                var linkedPhones = new[] { "cell_number", "mobile_no", "phone" }.Select(field => employee?.Value<string>(field))
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .Select(value => new string(value!.Where(char.IsDigit).ToArray()));
                if (!linkedPhones.Any(value => value == phoneDigits || (value.Length >= 10 && phoneDigits.Length >= 10 && value[^10..] == phoneDigits[^10..])))
                    throw new InvalidOperationException("You can only WhatsApp a number associated with your employee record.");
            }

            var payload = new Dictionary<string, string>
            {
                ["to"] = "+" + phoneDigits,
                ["message"] = request.Message.Trim(),
                ["reference_doctype"] = request.DocType,
                ["reference_docname"] = request.DocumentName
            };
            await erp.PostFormUrlEncodedAsync("/api/method/whatsapp.whatsapp.api.messages.send_message", payload);
            TempData["Success"] = "WhatsApp message sent through ERPNext and linked to this HR record.";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "HRMS WhatsApp could not be sent for {DocType}/{DocumentName}.", request.DocType, request.DocumentName);
            TempData["ErpNextError"] = ex.Message;
        }

        return Url.IsLocalUrl(request.ReturnUrl) ? LocalRedirect(request.ReturnUrl) : RedirectToAction(nameof(Index));
    }
}
