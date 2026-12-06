using System.Net.Http.Headers;
using ApiGateway.Contracts;

namespace ApiGateway.Clients;

/// <summary>Содержимое файла, проксируемое клиенту. Owner нужно освободить после отправки ответа.</summary>
public sealed record DownloadedFile(Stream Content, string ContentType, string FileName, IDisposable Owner);

/// <summary>Синхронный клиент к File Storing Service.</summary>
public sealed class FileStoringClient : DownstreamClientBase
{
    public FileStoringClient(HttpClient http)
        : base(http, "file-storing", "file_storing", "Сервис хранения файлов (File Storing Service)")
    {
    }

    public async Task<FileMetadataDto> Upload(string studentName, string assignmentId, IFormFile file, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(studentName), "studentName");
        form.Add(new StringContent(assignmentId), "assignmentId");

        var fileContent = new StreamContent(file.OpenReadStream());
        fileContent.Headers.ContentType = MediaTypeHeaderValue.TryParse(file.ContentType, out var mediaType)
            ? mediaType
            : new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "file", file.FileName);

        using var request = new HttpRequestMessage(HttpMethod.Post, "files") { Content = form };
        using var response = await Send(request, ct);
        return await ReadJson<FileMetadataDto>(response, ct);
    }

    public async Task<FileMetadataDto> GetMetadata(Guid submissionId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"files/{submissionId}");
        using var response = await Send(request, ct);
        return await ReadJson<FileMetadataDto>(response, ct);
    }

    public async Task<IReadOnlyList<FileMetadataDto>> List(string? assignmentId, CancellationToken ct)
    {
        var url = string.IsNullOrWhiteSpace(assignmentId)
            ? "files"
            : $"files?assignmentId={Uri.EscapeDataString(assignmentId.Trim())}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await Send(request, ct);
        return await ReadJson<List<FileMetadataDto>>(response, ct);
    }

    public async Task<DownloadedFile> Download(Guid submissionId, CancellationToken ct)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"files/{submissionId}/content");
        var response = await Send(request, ct, HttpCompletionOption.ResponseHeadersRead);
        try
        {
            await EnsureSuccess(response, ct);
            var stream = await response.Content.ReadAsStreamAsync(ct);
            var headers = response.Content.Headers;
            var contentType = headers.ContentType?.ToString() ?? "application/octet-stream";
            var fileName = headers.ContentDisposition?.FileNameStar
                           ?? headers.ContentDisposition?.FileName?.Trim('"')
                           ?? $"{submissionId}.bin";
            return new DownloadedFile(stream, contentType, fileName, response);
        }
        catch
        {
            response.Dispose();
            throw;
        }
        finally
        {
            request.Dispose();
        }
    }
}
