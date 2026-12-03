namespace BLL.DTOs.Validation.CreateValidation;

internal static class EventIdValidation
{
    public static bool IsValid(string? id) => id is { Length: 24 } && id.All(char.IsAsciiHexDigit);
}
