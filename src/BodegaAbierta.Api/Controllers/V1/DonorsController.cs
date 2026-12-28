using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Application.Privacy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BodegaAbierta.Api.Controllers.V1;

[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/donors")]
[Authorize(Policy = AuthPolicies.Staff)]
public sealed class DonorsController(DonorService donors, PersonalDataService personalData) : ApiControllerBase
{
    [HttpPost]
    [ProducesResponseType<DonorResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(CreateDonorRequest request, CancellationToken cancellationToken)
    {
        var donor = await donors.CreateAsync(request, cancellationToken);
        SetETag(donor.Version);
        return CreatedAtCollection(donor.Id, donor);
    }

    [HttpGet]
    public Task<PagedResult<DonorResponse>> List([FromQuery] ListDonorsQuery query, CancellationToken cancellationToken)
        => donors.ListAsync(query, cancellationToken);

    [HttpGet("{id:guid}")]
    [ProducesResponseType<DonorResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<DonorResponse> Get(Guid id, CancellationToken cancellationToken)
    {
        var donor = await donors.GetAsync(id, cancellationToken);
        SetETag(donor.Version);
        return donor;
    }

    /// <summary>Requires If-Match with the ETag of the last GET (optimistic concurrency).</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<DonorResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status428PreconditionRequired)]
    public async Task<DonorResponse> Update(Guid id, UpdateDonorRequest request, CancellationToken cancellationToken)
    {
        var donor = await donors.UpdateAsync(id, request, ReadIfMatch(), cancellationToken);
        SetETag(donor.Version);
        return donor;
    }

    /// <summary>ARCO access right: everything stored about this donor. Coordinators only.</summary>
    [HttpGet("{id:guid}/personal-data")]
    [Authorize(Policy = AuthPolicies.Coordinator)]
    [ProducesResponseType<DonorPersonalDataResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<DonorPersonalDataResponse> ExportPersonalData(Guid id, CancellationToken cancellationToken)
        => personalData.ExportDonorAsync(id, cancellationToken);

    /// <summary>
    /// ARCO cancellation right: removes the personal data for good and keeps the kilograms. Requires If-Match.
    /// Coordinators only.
    /// </summary>
    [HttpPost("{id:guid}/anonymize")]
    [Authorize(Policy = AuthPolicies.Coordinator)]
    [ProducesResponseType<DonorResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status428PreconditionRequired)]
    public async Task<DonorResponse> Anonymize(Guid id, CancellationToken cancellationToken)
    {
        var anonymized = await personalData.AnonymizeDonorAsync(id, ReadIfMatch(), cancellationToken);
        SetETag(anonymized.Version);
        return anonymized;
    }
}
