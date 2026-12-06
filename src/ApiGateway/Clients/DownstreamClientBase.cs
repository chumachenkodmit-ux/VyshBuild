using System.Net.Http.Json;
using System.Text.Json;

namespace ApiGateway.Clients;

/// <summary>
/// Общая логика синхронных вызовов внутренних сервисов:
/// сетевой сбой → 503, таймаут → 504, 5xx сервиса → 502, 4xx — пробрасываем как есть.
/// </summary>
public abstract class DownstreamClientBase
{
    protected DownstreamClientBase(HttpClient http, string serviceName, string errorPrefix, string displayName)
    {
        Http = http;
        ServiceName = serviceName;
        ErrorPrefix = errorPrefix;
        DisplayName = displayName;
    }

    public string ServiceName { get; }

    protected HttpClient Http { get; }

    protected string ErrorPrefix { get; }

    protected string DisplayName { get; }

    /// <summary>Быстрая проверка «жив ли сервис» для /api/health.</summary>
    public async Task<bool> IsAlive(CancellationToken ct)
    {
        try
        {
            using var response = await Http.GetAsync("health", ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    protected async Task<HttpResponseMessage> Send(
        HttpRequestMessage request,
        CancellationToken ct,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        try
        {
            return await Http.SendAsync(request, completion, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new DownstreamException(
                ServiceName,
                StatusCodes.Status503ServiceUnavailable,
                $"{ErrorPrefix}_unavailable",
                $"{DisplayName} недоступен: не удалось установить соединение. Попробуйте позже.",
                inner: ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new DownstreamException(
                ServiceName,
                StatusCodes.Status504GatewayTimeout,
                $"{ErrorPrefix}_timeout",
                $"{DisplayName} не ответил за {Http.Timeout.TotalSeconds:0} с.",
                inner: ex);
        }
    }

    protected async Task<T> ReadJson<T>(HttpResponseMessage response, CancellationToken ct)
    {
        await EnsureSuccess(response, ct);

        try
        {
            var value = await response.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
            if (value is not null)
            {
                return value;
            }
        }
        catch (JsonException)
        {
            // обработаем ниже
        }

        throw new DownstreamException(
            ServiceName,
            StatusCodes.Status502BadGateway,
            $"{ErrorPrefix}_bad_response",
            $"{DisplayName} вернул ответ, который gateway не смог разобрать.");
    }

    protected async Task EnsureSuccess(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var status = (int)response.StatusCode;
        var body = await response.Content.ReadAsStringAsync(ct);
        var error = DownstreamError.Parse(body);

        // 4xx — ошибка запроса клиента, 503/504 — сервис сам сообщает о недоступности своей зависимости:
        // такие коды отдаём клиенту как есть. Прочие 5xx — «плохой шлюз».
        var passThrough = status < 500 || status == StatusCodes.Status503ServiceUnavailable
                                       || status == StatusCodes.Status504GatewayTimeout;
        var clientStatus = passThrough ? status : StatusCodes.Status502BadGateway;

        var code = error.Code ?? status switch
        {
            StatusCodes.Status400BadRequest => "validation_error",
            StatusCodes.Status404NotFound => "not_found",
            _ when passThrough => $"{ErrorPrefix}_rejected",
            _ => $"{ErrorPrefix}_error",
        };
        var message = error.Message ?? $"{DisplayName} ответил кодом {status}.";
        if (!passThrough)
        {
            message = $"{DisplayName} вернул внутреннюю ошибку ({status}): {message}";
        }

        throw new DownstreamException(error.Service ?? ServiceName, clientStatus, code, message, error.Details);
    }
}
