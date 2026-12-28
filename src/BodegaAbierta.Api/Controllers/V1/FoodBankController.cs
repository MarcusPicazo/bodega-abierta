using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Application.DonorPortal;
using BodegaAbierta.Application.FoodBanks;
using BodegaAbierta.Application.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BodegaAbierta.Api.Controllers.V1;

[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/food-bank")]
[Authorize(Policy = AuthPolicies.ImpactReaders)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
public sealed class FoodBankController(FoodBankService foodBanks) : ApiControllerBase
{
    /// <summary>Name of the signed-in user's food bank.</summary>
    [HttpGet]
    public Task<FoodBankResponse> Get(CancellationToken cancellationToken)
        => foodBanks.GetCurrentAsync(cancellationToken);
}

[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/donor-portal")]
[Authorize(Policy = AuthPolicies.DonorPortal)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class DonorPortalController(DonorPortalService portal) : ApiControllerBase
{
    /// <summary>
    /// The signed-in donor's own donations and their estimated impact between two local dates (inclusive).
    /// 422 <c>donor_portal.not_linked</c> when the account is not linked to a donor.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DonorPortalResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public Task<DonorPortalResponse> Get([FromQuery] ImpactReportQuery query, CancellationToken cancellationToken)
        => portal.GetAsync(query, cancellationToken);
}
