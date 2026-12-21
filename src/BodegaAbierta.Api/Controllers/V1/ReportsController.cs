using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Application.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BodegaAbierta.Api.Controllers.V1;

[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/reports")]
[Authorize(Policy = AuthPolicies.ImpactReaders)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class ReportsController(ImpactReportService impact) : ApiControllerBase
{
    /// <summary>
    /// Kilograms rescued, distributed and wasted, waste %, equivalent rations and estimated CO₂e between two
    /// local dates (both inclusive), from the stock ledger. Example: <c>?from=2026-01-01&amp;to=2026-12-31</c>.
    /// </summary>
    [HttpGet("impact")]
    [ProducesResponseType<ImpactReportResponse>(StatusCodes.Status200OK)]
    public Task<ImpactReportResponse> Impact([FromQuery] ImpactReportQuery query, CancellationToken cancellationToken)
        => impact.GetAsync(query, cancellationToken);
}
