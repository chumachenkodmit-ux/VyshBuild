using System.Diagnostics;
using FileAnalysisService.Analysis;
using FileAnalysisService.Clients;
using FileAnalysisService.Contracts;
using FileAnalysisService.Data;
using FileAnalysisService.Entities;
using Microsoft.EntityFrameworkCore;

namespace FileAnalysisService.Services;

/// <summary>
/// Сценарий анализа: забрать файл из хранилища → прогнать эвристику → сохранить отчёт.
/// </summary>
public sealed class ReportService
{
    private readonly ReportsDbContext _db;
    private readonly FileStoringClient _storage;
    private readonly IBuildAnalyzer _analyzer;
    private readonly ILogger<ReportService> _logger;

    public ReportService(
        ReportsDbContext db,
        FileStoringClient storage,
        IBuildAnalyzer analyzer,
        ILogger<ReportService> logger)
    {
        _db = db;
        _storage = storage;
        _analyzer = analyzer;
        _logger = logger;
    }

    /// <summary>
    /// Анализирует сдачу и сохраняет отчёт. Возвращает отчёт и признак того, что он создан впервые
    /// (false — повторный анализ перезаписал существующий отчёт).
    /// </summary>
    public async Task<(BuildReportDto Report, bool Created)> Analyze(Guid submissionId, CancellationToken ct)
    {
        var metadata = await _storage.GetMetadata(submissionId, ct);
        var content = await _storage.DownloadContent(submissionId, ct);

        var stopwatch = Stopwatch.StartNew();
        var result = _analyzer.Analyze(metadata.FileName, content);
        stopwatch.Stop();

        var entity = await _db.Reports.FirstOrDefaultAsync(r => r.SubmissionId == submissionId, ct);
        var created = entity is null;
        if (entity is null)
        {
            entity = new BuildReportEntity { Id = Guid.NewGuid(), SubmissionId = submissionId };
            _db.Reports.Add(entity);
        }

        entity.StudentName = metadata.StudentName;
        entity.AssignmentId = metadata.AssignmentId;
        entity.FileName = metadata.FileName;
        entity.FileSizeBytes = content.LongLength;
        entity.Status = result.Status;
        entity.Success = result.Success;
        entity.ProjectType = result.ProjectType;
        entity.SourceFileCount = result.SourceFileCount;
        entity.Summary = result.Summary;
        entity.ChecksJson = ReportMapper.SerializeChecks(result.Checks);
        entity.AnalyzedAtUtc = DateTime.UtcNow;
        entity.DurationMs = stopwatch.ElapsedMilliseconds;
        entity.AnalysisRuns += 1;

        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Сдача {SubmissionId} ({Student}, {Assignment}) проверена: {Status} — {Summary}",
            submissionId, entity.StudentName, entity.AssignmentId, entity.Status, entity.Summary);

        return (ReportMapper.ToDto(entity), created);
    }

    public async Task<BuildReportDto?> FindById(Guid reportId, CancellationToken ct)
    {
        var entity = await _db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == reportId, ct);
        return entity is null ? null : ReportMapper.ToDto(entity);
    }

    public async Task<BuildReportDto?> FindBySubmission(Guid submissionId, CancellationToken ct)
    {
        var entity = await _db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.SubmissionId == submissionId, ct);
        return entity is null ? null : ReportMapper.ToDto(entity);
    }

    public async Task<AssignmentSummaryDto> GetAssignmentSummary(string assignmentId, CancellationToken ct)
    {
        var normalized = assignmentId.Trim();
        var reports = await _db.Reports.AsNoTracking()
            .Where(r => r.AssignmentId == normalized)
            .OrderBy(r => r.StudentName)
            .ThenBy(r => r.AnalyzedAtUtc)
            .ToListAsync(ct);

        var passed = reports.Count(r => r.Status == BuildStatus.Passed);
        var withWarnings = reports.Count(r => r.Status == BuildStatus.PassedWithWarnings);
        var failed = reports.Count(r => r.Status == BuildStatus.Failed);
        var successRate = reports.Count == 0 ? 0 : Math.Round((passed + withWarnings) / (double)reports.Count, 3);

        return new AssignmentSummaryDto(
            normalized,
            reports.Count,
            passed,
            withWarnings,
            failed,
            successRate,
            reports.Select(ReportMapper.ToShortDto).ToList());
    }
}
