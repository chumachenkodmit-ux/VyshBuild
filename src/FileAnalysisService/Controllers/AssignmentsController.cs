using FileAnalysisService.Contracts;
using FileAnalysisService.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileAnalysisService.Controllers;

/// <summary>Аналитика по заданиям.</summary>
[ApiController]
[Route("assignments")]
[Produces("application/json")]
public sealed class AssignmentsController : ControllerBase
{
    private readonly ReportService _reports;

    public AssignmentsController(ReportService reports)
    {
        _reports = reports;
    }

    /// <summary>Сводка отчётов по заданию: сколько зелёных и красных, список отчётов.</summary>
    [HttpGet("{assignmentId}/reports")]
    [ProducesResponseType(typeof(AssignmentSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AssignmentSummaryDto>> GetReports(string assignmentId, CancellationToken ct) =>
        Ok(await _reports.GetAssignmentSummary(assignmentId, ct));
}
