using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ApiGateway.Contracts;

/// <summary>Сдача работы: метаданные + файл (multipart/form-data).</summary>
public sealed class SubmitWorkRequest
{
    /// <summary>Кто сдаёт (ФИО или логин).</summary>
    [Required]
    [StringLength(200)]
    public string StudentName { get; set; } = string.Empty;

    /// <summary>Идентификатор задания, например hw3.</summary>
    [Required]
    [StringLength(100)]
    public string AssignmentId { get; set; } = string.Empty;

    /// <summary>Исходники: zip-архив проекта или одиночный файл с кодом.</summary>
    [Required]
    public IFormFile File { get; set; } = null!;
}

/// <summary>Метаданные файла от File Storing Service (внутренний контракт).</summary>
public sealed record FileMetadataDto(
    Guid Id,
    string StudentName,
    string AssignmentId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTime UploadedAt);

/// <summary>Сдача (submission) — как её видит клиент.</summary>
public sealed record SubmissionDto(
    Guid SubmissionId,
    string StudentName,
    string AssignmentId,
    string FileName,
    long SizeBytes,
    string Sha256,
    DateTime SubmittedAt)
{
    public static SubmissionDto From(FileMetadataDto file) => new(
        file.Id,
        file.StudentName,
        file.AssignmentId,
        file.FileName,
        file.SizeBytes,
        file.Sha256,
        file.UploadedAt);
}

/// <summary>Одна проверка из отчёта.</summary>
public sealed record CheckResultDto(string Name, string Status, string Message);

/// <summary>Build report. Status: Passed | PassedWithWarnings | Failed.</summary>
public sealed record BuildReportDto(
    Guid ReportId,
    Guid SubmissionId,
    string StudentName,
    string AssignmentId,
    string FileName,
    long FileSizeBytes,
    string Status,
    bool Success,
    string ProjectType,
    int SourceFileCount,
    string Summary,
    IReadOnlyList<CheckResultDto> Checks,
    DateTime AnalyzedAt,
    long DurationMs,
    int AnalysisRuns);

/// <summary>Краткая строка отчёта.</summary>
public sealed record ReportShortDto(
    Guid ReportId,
    Guid SubmissionId,
    string StudentName,
    string FileName,
    string Status,
    bool Success,
    string ProjectType,
    string Summary,
    DateTime AnalyzedAt);

/// <summary>Сводка по заданию от File Analysis Service (внутренний контракт).</summary>
public sealed record AssignmentSummaryDto(
    string AssignmentId,
    int TotalReports,
    int Passed,
    int PassedWithWarnings,
    int Failed,
    double SuccessRate,
    IReadOnlyList<ReportShortDto> Reports);

/// <summary>Результат успешной сдачи: сохранённая сдача и её build report.</summary>
public sealed record SubmissionResultDto(SubmissionDto Submission, BuildReportDto Report);

/// <summary>Сдача сохранена, но анализ выполнить не удалось.</summary>
public sealed record SubmissionAnalysisFailedDto(
    string Error,
    string Message,
    string Service,
    SubmissionDto Submission,
    string RetryUrl);

/// <summary>Карточка сдачи: метаданные + отчёт (если есть).</summary>
public sealed record SubmissionDetailsDto(
    SubmissionDto Submission,
    BuildReportDto? Report,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReportError);

/// <summary>Аналитика по заданию для преподавателя.</summary>
public sealed record AssignmentReportsDto(
    string AssignmentId,
    int TotalSubmissions,
    int Analyzed,
    int Passed,
    int PassedWithWarnings,
    int Failed,
    double SuccessRate,
    IReadOnlyList<ReportShortDto> Reports,
    IReadOnlyList<SubmissionDto> NotAnalyzed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Warning);

/// <summary>Состояние системы.</summary>
public sealed record HealthDto(string Status, IReadOnlyDictionary<string, string> Services);

/// <summary>Единый формат ошибки gateway.</summary>
public sealed record ErrorResponse(
    string Error,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Service = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonElement? Details = null);
