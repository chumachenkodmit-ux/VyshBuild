using System.Net;
using System.Net.Http.Json;
using ApiGateway.Contracts;

namespace ApiGateway.Clients;

/// <summary>Синхронный клиент к File Analysis (Build) Service.</summary>
public sealed class FileAnalysisClient : DownstreamClientBase
{
    public FileAnalysisClient(HttpClient http)
        : base(http, "file-analysis", "file_analysis", "Сервис анализа (File Analysis Service)")
    {
    }

    public async Task<BuildReportDto> Analyze(Guid submissionId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "reports")
        {
            Content = JsonContent.Create(new { submissionId }),
        };
        using var response = await Send(request, ct);
        return await ReadJson<BuildReportDto>(response, ct);
    }

    public async Task<BuildReportDto?> FindBySubmission(Guid submissionId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"reports/by-submission/{submissionId}");
        using var response = await Send(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadJson<BuildReportDto>(response, ct);
    }

    public async Task<BuildReportDto> GetReport(Guid reportId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"reports/{reportId}");
        using var response = await Send(request, ct);
        return await ReadJson<BuildReportDto>(response, ct);
    }

    public async Task<AssignmentSummaryDto> GetAssignmentSummary(string assignmentId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"assignments/{Uri.EscapeDataString(assignmentId.Trim())}/reports");
        using var response = await Send(request, ct);
        return await ReadJson<AssignmentSummaryDto>(response, ct);
    }
}
