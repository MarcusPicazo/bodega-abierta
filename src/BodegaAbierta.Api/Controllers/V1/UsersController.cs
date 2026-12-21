using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BodegaAbierta.Api.Controllers.V1;

/// <summary>Users of the current food bank. Coordinators only.</summary>
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/users")]
[Authorize(Policy = AuthPolicies.Coordinator)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class UsersController(UserService users) : ApiControllerBase
{
    /// <summary>Creates a user in the caller's food bank (never another one). 409 if the email is taken.</summary>
    [HttpPost]
    [ProducesResponseType<UserResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var user = await users.CreateAsync(request, cancellationToken);
        return CreatedAtCollection(user.Id, user);
    }

    [HttpGet]
    public Task<IReadOnlyList<UserResponse>> List(CancellationToken cancellationToken)
        => users.ListAsync(cancellationToken);
}
