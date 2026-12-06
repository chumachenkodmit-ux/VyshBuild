using ApiGateway.Clients;
using ApiGateway.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace ApiGateway.Controllers;

/// <summary>Отчёты о проверке.</summary>
[ApiController]
[Route("api/reports")]
[Produces("application/json")]
public sealed class ReportsController : ControllerBase
{
    private readonly FileAnalysisClient _analysis;

    public ReportsController(FileAnalysisClient analysis)
    {
        _analysis = analysis;
    }

    /// <summary>Build report по его идентификатору.</summary>
    [HttpGet("{reportId:guid}")]
    [ProducesResponseType(typeof(BuildReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<BuildReportDto>> GetById(Guid reportId, CancellationToken ct) =>
        Ok(await _analysis.GetReport(reportId, ct));
}
