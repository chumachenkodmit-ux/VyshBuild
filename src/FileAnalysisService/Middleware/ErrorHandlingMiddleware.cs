using FileAnalysisService.Clients;
using FileAnalysisService.Contracts;

namespace FileAnalysisService.Middleware;

/// <summary>
/// Переводит исключения в JSON-ответы с понятным текстом вместо «пустого» 500.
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
        catch (SubmissionNotFoundException ex)
        {
            await Write(context, StatusCodes.Status404NotFound, new ErrorResponse("submission_not_found", ex.Message));
        }
        catch (DependencyException ex)
        {
            _logger.LogWarning("Зависимость {Service} недоступна: {Message}", ex.Service, ex.Message);
            await Write(context, ex.StatusCode, new ErrorResponse(ex.ErrorCode, ex.Message, ex.Service));
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogError(ex, "Необработанная ошибка при обработке {Path}", context.Request.Path);
            await Write(
                context,
                StatusCodes.Status500InternalServerError,
                new ErrorResponse("internal_error", "Внутренняя ошибка сервиса анализа.", "file-analysis"));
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
