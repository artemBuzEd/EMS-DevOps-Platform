using System.Net;

namespace BLL.Exceptions;

public class CustomException : Exception
{
    public List<string>? ErrorMessages { get; }
    public HttpStatusCode StatusCode { get; }

    public CustomException(string message,
        List<string>? errors = default,
        HttpStatusCode statusCode = HttpStatusCode.InternalServerError,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorMessages = errors;
        StatusCode = statusCode;
    }
}