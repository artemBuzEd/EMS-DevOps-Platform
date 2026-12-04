using System.Net;

namespace BLL.Exceptions;

public class ConflictException(string message) : CustomException(message, statusCode: HttpStatusCode.Conflict);
