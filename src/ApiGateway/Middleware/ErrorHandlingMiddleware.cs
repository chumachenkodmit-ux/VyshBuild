using ApiGateway.Clients;
using ApiGateway.Contracts;

namespace ApiGateway.Middleware;

/// <summary>
/// Последний рубеж: любая ошибка превращается в JSON с кодом, понятным текстом и именем сервиса-виновника.
/// Никаких «молчаливых» 500 без тела.
/// </summary>
public sealed class ErrorHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlingMiddleware> _logger;

    public ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (DownstreamException ex)
        {
            _logger.LogWarning(
                "Ошибка сервиса {Service} ({Status}): {Message}", ex.Service, ex.StatusCode, ex.Message);
            await Write(context, ex.StatusCode, new ErrorResponse(ex.ErrorCode, ex.Message, ex.Service, ex.Details));
        }
        catch (BadHttpRequestException ex)
        {
            await Write(context, ex.StatusCode, new ErrorResponse("bad_request", ex.Message, "api-gateway"));
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogError(ex, "Необработанная ошибка при обработке {Path}", context.Request.Path);
            await Write(
                context,
                StatusCodes.Status500InternalServerError,
                new ErrorResponse("internal_error", "Внутренняя ошибка API Gateway.", "api-gateway"));
        }
    }

    private static async Task Write(HttpContext context, int statusCode, ErrorResponse body)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(body);
    }
}
