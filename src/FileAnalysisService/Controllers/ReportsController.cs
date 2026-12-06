using FileAnalysisService.Contracts;
using FileAnalysisService.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileAnalysisService.Controllers;

/// <summary>Запуск анализа «на сборку» и выдача отчётов.</summary>
[ApiController]
[Route("reports")]
[Produces("application/json")]
public sealed class ReportsController : ControllerBase
{
    private readonly ReportService _reports;

    public ReportsController(ReportService reports)
    {
        _reports = reports;
    }

    /// <summary>Проанализировать сдачу (синхронно) и сохранить build report.</summary>
    /// <remarks>Файл забирается из File Storing Service по submissionId. Повторный вызов перезаписывает отчёт.</remarks>
    /// <response code="201">Отчёт создан.</response>
    /// <response code="200">Отчёт пересчитан (повторный анализ).</response>
    /// <response code="404">Сдача не найдена в хранилище.</response>
    /// <response code="502">Хранилище ответило ошибкой.</response>
    /// <response code="503">Хранилище недоступно.</response>
    /// <response code="504">Хранилище не ответило вовремя.</response>
    [HttpPost]
    [ProducesResponseType(typeof(BuildReportDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(BuildReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status502BadGateway)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status504GatewayTimeout)]
    public async Task<ActionResult<BuildReportDto>> Analyze([FromBody] AnalyzeRequest request, CancellationToken ct)
    {
        if (request.SubmissionId == Guid.Empty)
        {
            return BadRequest(new ErrorResponse("submission_id_required", "Поле submissionId обязательно."));
        }

        var (report, created) = await _reports.Analyze(request.SubmissionId, ct);
        return created
            ? CreatedAtAction(nameof(GetById), new { reportId = report.ReportId }, report)
            : Ok(report);
    }

    /// <summary>Отчёт по идентификатору.</summary>
    [HttpGet("{reportId:guid}")]
    [ProducesResponseType(typeof(BuildReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BuildReportDto>> GetById(Guid reportId, CancellationToken ct)
    {
        var report = await _reports.FindById(reportId, ct);
        return report is null
            ? NotFound(new ErrorResponse("report_not_found", $"Отчёт {reportId} не найден."))
            : Ok(report);
    }

    /// <summary>Отчёт по идентификатору сдачи.</summary>
    [HttpGet("by-submission/{submissionId:guid}")]
    [ProducesResponseType(typeof(BuildReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BuildReportDto>> GetBySubmission(Guid submissionId, CancellationToken ct)
    {
        var report = await _reports.FindBySubmission(submissionId, ct);
        return report is null
            ? NotFound(new ErrorResponse("report_not_found", $"Для сдачи {submissionId} отчёта пока нет."))
            : Ok(report);
    }
}
