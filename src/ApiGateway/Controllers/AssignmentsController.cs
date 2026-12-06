using ApiGateway.Clients;
using ApiGateway.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace ApiGateway.Controllers;

/// <summary>Аналитика для преподавателя.</summary>
[ApiController]
[Route("api/assignments")]
[Produces("application/json")]
public sealed class AssignmentsController : ControllerBase
{
    private readonly FileStoringClient _storing;
    private readonly FileAnalysisClient _analysis;

    public AssignmentsController(FileStoringClient storing, FileAnalysisClient analysis)
    {
        _storing = storing;
        _analysis = analysis;
    }

    /// <summary>Сводка по заданию: статусы проверок и итог «собралось / не собралось» по всем сдачам.</summary>
    /// <remarks>
    /// Отчёты берутся из File Analysis Service, список сдач — из File Storing Service.
    /// Сдачи, для которых отчёта нет (анализ был недоступен), попадают в notAnalyzed.
    /// Если недоступно только хранилище — сводка всё равно вернётся, с предупреждением в warning.
    /// </remarks>
    [HttpGet("{assignmentId}/reports")]
    [ProducesResponseType(typeof(AssignmentReportsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AssignmentReportsDto>> GetReports(string assignmentId, CancellationToken ct)
    {
        var summary = await _analysis.GetAssignmentSummary(assignmentId, ct);

        IReadOnlyList<FileMetadataDto>? submissions = null;
        string? warning = null;
        try
        {
            submissions = await _storing.List(assignmentId, ct);
        }
        catch (DownstreamException ex)
        {
            warning = $"Список сдач недоступен, показаны только проверенные работы: {ex.Message}";
        }

        var analyzedIds = summary.Reports.Select(r => r.SubmissionId).ToHashSet();
        var notAnalyzed = submissions?
            .Where(s => !analyzedIds.Contains(s.Id))
            .Select(SubmissionDto.From)
            .ToList() ?? new List<SubmissionDto>();

        return Ok(new AssignmentReportsDto(
            summary.AssignmentId,
            submissions?.Count ?? summary.TotalReports,
            summary.TotalReports,
            summary.Passed,
            summary.PassedWithWarnings,
            summary.Failed,
            summary.SuccessRate,
            summary.Reports,
            notAnalyzed,
            warning));
    }
}
