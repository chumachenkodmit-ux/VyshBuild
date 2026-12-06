using System.Net;
using System.Text.Json;

namespace FileAnalysisService.Clients;

/// <summary>Метаданные файла в том виде, в каком их отдаёт File Storing Service.</summary>
public sealed record StoredFileInfo(
    Guid Id,
    string StudentName,
    string AssignmentId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTime UploadedAt);

/// <summary>
/// Синхронный HTTP-клиент к File Storing Service. Любой сбой сети/таймаут превращается
/// в <see cref="DependencyException"/> с понятным сообщением.
/// </summary>
public sealed class FileStoringClient
{
    public const string ServiceName = "file-storing";

    private readonly HttpClient _http;

    public FileStoringClient(HttpClient http)
    {
        _http = http;
    }

    public async Task<StoredFileInfo> GetMetadata(Guid submissionId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"files/{submissionId}");
        using var response = await Send(request, ct);
        EnsureSuccess(response, submissionId);

        try
        {
            var info = await response.Content.ReadFromJsonAsync<StoredFileInfo>(cancellationToken: ct);
            if (info is not null)
            {
                return info;
            }
        }
        catch (JsonException)
        {
            // обработаем ниже как некорректный ответ
        }

        throw new DependencyException(
            ServiceName,
            StatusCodes.Status502BadGateway,
            "file_storing_bad_response",
            "Сервис хранения файлов вернул некорректные метаданные.");
    }

    public async Task<byte[]> DownloadContent(Guid submissionId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"files/{submissionId}/content");
        using var response = await Send(request, ct);
        EnsureSuccess(response, submissionId);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new DependencyException(
                ServiceName,
                StatusCodes.Status503ServiceUnavailable,
                "file_storing_unavailable",
                "Сервис хранения файлов недоступен — не удалось получить файл для анализа.",
                ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new DependencyException(
                ServiceName,
                StatusCodes.Status504GatewayTimeout,
                "file_storing_timeout",
                $"Сервис хранения файлов не ответил за {_http.Timeout.TotalSeconds:0} с.",
                ex);
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response, Guid submissionId)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new SubmissionNotFoundException(submissionId);
        }

        throw new DependencyException(
            ServiceName,
            StatusCodes.Status502BadGateway,
            "file_storing_error",
            $"Сервис хранения файлов ответил ошибкой {(int)response.StatusCode} при запросе сдачи {submissionId}.");
    }
}
