using ApiGateway.Clients;
using ApiGateway.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace ApiGateway.Controllers;

/// <summary>Состояние системы.</summary>
[ApiController]
[Route("api/health")]
[Produces("application/json")]
public sealed class HealthController : ControllerBase
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly FileStoringClient _storing;
    private readonly FileAnalysisClient _analysis;

    public HealthController(FileStoringClient storing, FileAnalysisClient analysis)
    {
        _storing = storing;
        _analysis = analysis;
    }

    /// <summary>Gateway опрашивает /health каждого сервиса и показывает, кто жив.</summary>
    /// <response code="200">Все сервисы доступны.</response>
    /// <response code="503">Хотя бы один сервис недоступен (status = degraded).</response>
    [HttpGet]
    [ProducesResponseType(typeof(HealthDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(HealthDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<HealthDto>> Get(CancellationToken ct)
    {
        using var probe = CancellationTokenSource.CreateLinkedTokenSource(ct);
        probe.CancelAfter(ProbeTimeout);

        var storingAlive = _storing.IsAlive(probe.Token);
        var analysisAlive = _analysis.IsAlive(probe.Token);
        await Task.WhenAll(storingAlive, analysisAlive);

        var services = new Dictionary<string, string>
        {
            ["api-gateway"] = "up",
            [_storing.ServiceName] = await storingAlive ? "up" : "down",
            [_analysis.ServiceName] = await analysisAlive ? "up" : "down",
        };

        var allUp = services.Values.All(state => state == "up");
        var health = new HealthDto(allUp ? "ok" : "degraded", services);
        return allUp ? Ok(health) : StatusCode(StatusCodes.Status503ServiceUnavailable, health);
    }
}
