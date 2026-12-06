using System.Text.Json;

namespace ApiGateway.Clients;

/// <summary>
/// Ошибка при обращении к внутреннему сервису. StatusCode — код, который получит клиент gateway.
/// </summary>
public sealed class DownstreamException : Exception
{
    public DownstreamException(
        string service,
        int statusCode,
        string errorCode,
        string message,
        JsonElement? details = null,
        Exception? inner = null)
        : base(message, inner)
    {
        Service = service;
        StatusCode = statusCode;
        ErrorCode = errorCode;
        Details = details;
    }

    /// <summary>Какой сервис стал причиной ошибки.</summary>
    public string Service { get; }

    public int StatusCode { get; }

    public string ErrorCode { get; }

    /// <summary>Подробности от сервиса (например, ошибки валидации полей).</summary>
    public JsonElement? Details { get; }
}

/// <summary>Разбор тела ошибки внутреннего сервиса: наш формат {error, message, service} или ProblemDetails.</summary>
internal sealed record DownstreamError(string? Code, string? Message, string? Service, JsonElement? Details)
{
    private const int MaxRawMessageLength = 300;

    public static DownstreamError Parse(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new DownstreamError(null, null, null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new DownstreamError(null, null, null, root.Clone());
            }

            JsonElement? details = root.TryGetProperty("errors", out var errors) ? errors.Clone() : null;
            return new DownstreamError(
                GetString(root, "error"),
                GetString(root, "message") ?? GetString(root, "title"),
                GetString(root, "service"),
                details);
        }
        catch (JsonException)
        {
            var raw = body.Length > MaxRawMessageLength ? body[..MaxRawMessageLength] + "…" : body;
            return new DownstreamError(null, raw, null, null);
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
