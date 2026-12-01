using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SmartQuote.API.Shared.Application.Security;
using SmartQuote.Modules.EvaluationSimulation.Application;
using SmartQuote.Modules.EvaluationSimulation.Application.Ports;
using SmartQuote.Modules.EvaluationSimulation.Application.Views;

namespace SmartQuote.Modules.EvaluationSimulation.Interfaces.REST;

[ApiController]
[Authorize(Roles = SmartQuoteRoles.PurchasingStaff)]
[Route("api/v1/simulations/{runId:guid}")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class SimulationHistoryController(HistoricalSimulationComparison comparison,
    HistoricalSimulationReader history, ISimulationWorkbookExporter exporter) : ControllerBase
{
    private const string ExcelContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    [HttpGet("comparison")]
    [Authorize(Roles = SmartQuoteRoles.PurchaseManager)]
    [ProducesResponseType<SimulationComparisonView>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SimulationComparisonView>> Compare(Guid runId, [FromQuery] Guid targetRunId, CancellationToken ct)
    {
        if (targetRunId == Guid.Empty) throw new ArgumentException("A target simulation id is required.");
        return Ok(await comparison.CompareAsync(runId, targetRunId, ct));
    }

    [HttpGet("comparative-export")]
    [ProducesResponseType<byte[]>(StatusCodes.Status200OK, ExcelContentType)]
    public async Task<IActionResult> Export(Guid runId, CancellationToken ct)
    {
        var simulation = await history.ReadAsync(runId, ct);
        return File(exporter.Export(simulation, ct), ExcelContentType, $"smartquote-simulacion-{runId:D}.xlsx");
    }
}
