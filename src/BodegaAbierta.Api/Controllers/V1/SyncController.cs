using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Application.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BodegaAbierta.Api.Controllers.V1;

[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/sync")]
[Authorize(Policy = AuthPolicies.Staff)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
public sealed class SyncController(SyncService sync) : ApiControllerBase
{
    /// <summary>
    /// Uploads movements recorded without a connection. Always 200 with one result per movement (Applied,
    /// Duplicate or Rejected with a code): one bad movement never blocks the others. Safe to send again.
    /// </summary>
    [HttpPost("movements")]
    [ProducesResponseType<SyncMovementsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<SyncMovementsResponse> Movements(SyncMovementsRequest request, CancellationToken cancellationToken)
        => sync.SyncMovementsAsync(request, cancellationToken);
}
