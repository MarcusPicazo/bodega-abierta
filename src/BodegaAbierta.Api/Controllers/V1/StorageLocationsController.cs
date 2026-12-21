using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Application.StorageLocations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BodegaAbierta.Api.Controllers.V1;

[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/storage-locations")]
[Authorize(Policy = AuthPolicies.Staff)]
public sealed class StorageLocationsController(StorageLocationService locations) : ApiControllerBase
{
    /// <summary>Coordinators only: the warehouse layout changes rarely.</summary>
    [HttpPost]
    [Authorize(Policy = AuthPolicies.Coordinator)]
    [ProducesResponseType<StorageLocationResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateStorageLocationRequest request, CancellationToken cancellationToken)
    {
        var location = await locations.CreateAsync(request, cancellationToken);
        return CreatedAtCollection(location.Id, location);
    }

    [HttpGet]
    public Task<IReadOnlyList<StorageLocationResponse>> List(CancellationToken cancellationToken)
        => locations.ListAsync(cancellationToken);
}
