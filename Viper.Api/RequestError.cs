using System.Security.Claims;

namespace Viper.Api;

internal sealed class RequestError(string message, int statusCode = 400) : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public static RequestError NotFound(string message) => new(message, 404);
    public static RequestError Conflict(string message) => new(message, 409);

    public static string Text(string? value, string label, int limit, int min = 1)
    {
        var trimmed = value?.Trim() ?? "";
        if (trimmed.Length < min || trimmed.Length > limit)
            throw new RequestError($"Поле «{label}» должно содержать от {min} до {limit} символов.");
        return trimmed;
    }

    public static int UserId(ClaimsPrincipal user) => int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
