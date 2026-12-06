using FileAnalysisService.Analysis;

namespace FileAnalysisService.Entities;

/// <summary>
/// Сохранённый build report. На одну сдачу — один отчёт: повторный анализ перезаписывает его
/// и увеличивает счётчик запусков.
/// </summary>
public sealed class BuildReportEntity
{
    public Guid Id { get; set; }

    public Guid SubmissionId { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public string AssignmentId { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public long FileSizeBytes { get; set; }

    public BuildStatus Status { get; set; }

    public bool Success { get; set; }

    public string ProjectType { get; set; } = string.Empty;

    public int SourceFileCount { get; set; }

    public string Summary { get; set; } = string.Empty;

    /// <summary>Список проверок в JSON — структура меняется вместе с анализатором, отдельная таблица не нужна.</summary>
    public string ChecksJson { get; set; } = "[]";

    public DateTime AnalyzedAtUtc { get; set; }

    public long DurationMs { get; set; }

    public int AnalysisRuns { get; set; }
}
