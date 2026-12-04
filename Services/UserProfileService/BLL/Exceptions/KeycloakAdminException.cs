using System.Net;

namespace BLL.Exceptions;

public class KeycloakAdminException(string message, Exception? innerException = null)
    : CustomException(message, statusCode: HttpStatusCode.BadGateway, innerException: innerException);
