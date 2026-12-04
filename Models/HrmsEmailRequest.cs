namespace Erp_Aits.Models;

public sealed class HrmsEmailRequest
{
    public string DocType { get; set; } = "";
    public string DocumentName { get; set; } = "";
    public string Recipient { get; set; } = "";
    public string PhoneNumber { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Message { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
}
