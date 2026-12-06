using System.Net;

namespace Erp_Aits.Infrastructure.ErpNext
{
    public class ErpNextApiException : Exception
    {
        public ErpNextApiException(
            string message,
            HttpStatusCode? statusCode = null,
            string? responseBody = null,
            Exception? innerException = null,
            string? title = null,
            string? exceptionType = null)
            : base(message, innerException)
        {
            StatusCode = statusCode;
            ResponseBody = responseBody;
            Title = title;
            ExceptionType = exceptionType;
        }

        public HttpStatusCode? StatusCode { get; }
        public string? ResponseBody { get; }
        public string? Title { get; }
        public string? ExceptionType { get; }
    }
}
