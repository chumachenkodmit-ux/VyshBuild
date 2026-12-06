using ApiGateway.Clients;
using ApiGateway.Configuration;
using ApiGateway.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace ApiGateway.Controllers;

/// <summary>Сдачи работ: приём, просмотр, повторный анализ, скачивание исходника.</summary>
[ApiController]
[Route("api/submissions")]
public sealed class SubmissionsController : ControllerBase
{
    private readonly FileStoringClient _storing;
    private readonly FileAnalysisClient _analysis;
    private readonly ILogger<SubmissionsController> _logger;

    public SubmissionsController(
        FileStoringClient storing,
        FileAnalysisClient analysis,
        ILogger<SubmissionsController> logger)
    {
        _storing = storing;
        _analysis = analysis;
        _logger = logger;
    }

    /// <summary>Сдать работу: сохранить файл и сразу синхронно проверить его «на сборку».</summary>
    /// <remarks>
    /// Оркестрация: Gateway → File Storing (сохранить) → File Analysis (проверить) → ответ клиенту.
    /// Если хранилище недоступно — 503 и ничего не сохраняется.
    /// Если недоступен анализ — файл уже сохранён: вернётся 503 с submissionId и ссылкой на повторный анализ.
    /// </remarks>
    /// <response code="201">Работа сохранена и проверена, в ответе — build report.</response>
    /// <response code="400">Не заполнены поля или не приложен файл.</response>
    /// <response code="502">Внутренний сервис вернул ошибку.</response>
    /// <response code="503">Сервис хранения или анализа недоступен (см. поле service).</response>
    /// <response code="504">Внутренний сервис не ответил вовремя.</response>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(UploadLimits.MaxFileBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxFileBytes)]
    [ProducesResponseType(typeof(SubmissionResultDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(SubmissionAnalysisFailedDto), StatusCodes.Status502BadGateway)]
    [ProducesResponseType(typeof(SubmissionAnalysisFailedDto), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(SubmissionAnalysisFailedDto), StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> Submit([FromForm] SubmitWorkRequest request, CancellationToken ct)
    {
        // Шаг 1. Сохранить файл. Если хранилище лежит — DownstreamException → 503, дальше не идём.
        var stored = await _storing.Upload(request.StudentName.Trim(), request.AssignmentId.Trim(), request.File, ct);
        var submission = SubmissionDto.From(stored);

        // Шаг 2. Синхронно запустить анализ.
        BuildReportDto report;
        try
        {
            report = await _analysis.Analyze(stored.Id, ct);
        }
        catch (DownstreamException ex)
        {
            _logger.LogWarning(
                "Сдача {SubmissionId} сохранена, но анализ не выполнен: {Message}", stored.Id, ex.Message);

            var retryUrl = Url.Action(nameof(Reanalyze), new { submissionId = stored.Id })
                           ?? $"/api/submissions/{stored.Id}/analyze";
            var statusCode = ex.StatusCode >= 500 ? ex.StatusCode : StatusCodes.Status502BadGateway;
            return StatusCode(statusCode, new SubmissionAnalysisFailedDto(
                ex.ErrorCode,
                $"Работа сохранена (submissionId = {stored.Id}), но проверка не выполнена: {ex.Message} " +
                $"Повторите анализ позже: POST {retryUrl}",
                ex.Service,
                submission,
                retryUrl));
        }

        _logger.LogInformation(
            "Сдача {SubmissionId} от {Student} по {Assignment}: {Status}",
            stored.Id, stored.StudentName, stored.AssignmentId, report.Status);

        return CreatedAtAction(
            nameof(GetById),
            new { submissionId = stored.Id },
            new SubmissionResultDto(submission, report));
    }

    /// <summary>Список сдач (опционально — по заданию).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SubmissionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<IReadOnlyList<SubmissionDto>>> List([FromQuery] string? assignmentId, CancellationToken ct)
    {
        var files = await _storing.List(assignmentId, ct);
        return Ok(files.Select(SubmissionDto.From).ToList());
    }

    /// <summary>Карточка сдачи: метаданные и build report.</summary>
    /// <remarks>Если сервис анализа недоступен, метаданные всё равно вернутся, а в reportError будет причина.</remarks>
    [HttpGet("{submissionId:guid}")]
    [ProducesResponseType(typeof(SubmissionDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<SubmissionDetailsDto>> GetById(Guid submissionId, CancellationToken ct)
    {
        var stored = await _storing.GetMetadata(submissionId, ct);

        BuildReportDto? report = null;
        string? reportError = null;
        try
        {
            report = await _analysis.FindBySubmission(submissionId, ct);
            if (report is null)
            {
                reportError = $"Отчёт ещё не сформирован. Запустите анализ: POST /api/submissions/{submissionId}/analyze";
            }
        }
        catch (DownstreamException ex)
        {
            reportError = ex.Message;
        }

        return Ok(new SubmissionDetailsDto(SubmissionDto.From(stored), report, reportError));
    }

    /// <summary>Build report сдачи.</summary>
    [HttpGet("{submissionId:guid}/report")]
    [ProducesResponseType(typeof(BuildReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<BuildReportDto>> GetReport(Guid submissionId, CancellationToken ct)
    {
        var report = await _analysis.FindBySubmission(submissionId, ct);
        return report is null
            ? NotFound(new ErrorResponse(
                "report_not_found",
                $"Для сдачи {submissionId} отчёта нет. Запустите анализ: POST /api/submissions/{submissionId}/analyze",
                "file-analysis"))
            : Ok(report);
    }

    /// <summary>Повторно проверить уже сохранённую сдачу (например, если анализ был недоступен).</summary>
    [HttpPost("{submissionId:guid}/analyze")]
    [ProducesResponseType(typeof(BuildReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<BuildReportDto>> Reanalyze(Guid submissionId, CancellationToken ct) =>
        Ok(await _analysis.Analyze(submissionId, ct));

    /// <summary>Скачать исходный файл сдачи.</summary>
    [HttpGet("{submissionId:guid}/file")]
    [ProducesResponseType(typeof(FileResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Download(Guid submissionId, CancellationToken ct)
    {
        var file = await _storing.Download(submissionId, ct);
        HttpContext.Response.RegisterForDispose(file.Owner);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
