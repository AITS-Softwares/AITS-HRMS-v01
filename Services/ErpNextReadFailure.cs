using System.Net;
using Erp_Aits.Infrastructure.ErpNext;

namespace Erp_Aits.Services;

public static class ErpNextReadFailure
{
    public static string Describe(Exception error, string doctype) => error is ErpNextApiException api
        ? api.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "The saved ERPNext credentials were rejected. Update and test the connection in API Configuration.",
            HttpStatusCode.Forbidden => $"The connected ERPNext user cannot read {doctype} records. Check its roles and company permissions in ERPNext.",
            HttpStatusCode.NotFound => $"The connected ERPNext site could not find {doctype}. Check that the required module is installed and accessible on this site.",
            _ => $"{doctype} records could not be loaded from the current ERPNext connection. Check the integration log for the error details."
        }
        : $"{doctype} records could not be loaded. Check the ERPNext connection and integration log, then try again.";
}
