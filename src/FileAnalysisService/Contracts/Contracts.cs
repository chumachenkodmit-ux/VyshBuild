using System.Text.Json;
using System.Text.Json.Serialization;
using FileAnalysisService.Analysis;
using FileAnalysisService.Entities;

namespace FileAnalysisService.Contracts;

/// <summary>Запрос на анализ сдачи, уже сохранённой в File Storing Service.</summary>
public sealed record AnalyzeRequest(Guid SubmissionId);

/// <summary>Полный build report.</summary>
public sealed record BuildReportDto(
    Guid ReportId,
    Guid SubmissionId,
    string StudentName,
    string AssignmentId,
    string FileName,
    long FileSizeBytes,
    BuildStatus Status,
    bool Success,
    string ProjectType,
    int SourceFileCount,
    string Summary,
    IReadOnlyList<CheckResult> Checks,
    DateTime AnalyzedAt,
    long DurationMs,
    int AnalysisRuns);

/// <summary>Краткая строка отчёта для сводки по заданию.</summary>
public sealed record ReportShortDto(
    Guid ReportId,
    Guid SubmissionId,
    string StudentName,
    string FileName,
    BuildStatus Status,
    bool Success,
    string ProjectType,
    string Summary,
    DateTime AnalyzedAt);

/// <summary>Сводка по заданию для преподавателя.</summary>
public sealed record AssignmentSummaryDto(
    string AssignmentId,
    int TotalReports,
    int Passed,
    int PassedWithWarnings,
    int Failed,
    double SuccessRate,
    IReadOnlyList<ReportShortDto> Reports);

/// <summary>Единый формат ошибки сервиса.</summary>
public sealed record ErrorResponse(
    string Error,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Service = null);

/// <summary>Общие настройки сериализации (enum — строками).</summary>
public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}

public static class ReportMapper
{
    public static BuildReportDto ToDto(BuildReportEntity entity) => new(
        entity.Id,
        entity.SubmissionId,
        entity.StudentName,
        entity.AssignmentId,
        entity.FileName,
        entity.FileSizeBytes,
        entity.Status,
        entity.Success,
        entity.ProjectType,
        entity.SourceFileCount,
        entity.Summary,
        JsonSerializer.Deserialize<List<CheckResult>>(entity.ChecksJson, JsonDefaults.Options) ?? new List<CheckResult>(),
        AsUtc(entity.AnalyzedAtUtc),
        entity.DurationMs,
        entity.AnalysisRuns);

    public static ReportShortDto ToShortDto(BuildReportEntity entity) => new(
        entity.Id,
        entity.SubmissionId,
        entity.StudentName,
        entity.FileName,
        entity.Status,
        entity.Success,
        entity.ProjectType,
        entity.Summary,
        AsUtc(entity.AnalyzedAtUtc));

    public static string SerializeChecks(IReadOnlyList<CheckResult> checks) =>
        JsonSerializer.Serialize(checks, JsonDefaults.Options);

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
