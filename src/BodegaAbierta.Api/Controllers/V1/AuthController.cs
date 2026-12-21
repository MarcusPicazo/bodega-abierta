using Asp.Versioning;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BodegaAbierta.Api.Controllers.V1;

/// <summary>Sign in with email and password; get and rotate tokens. No X-FoodBank-Id needed here.</summary>
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/auth")]
[AllowAnonymous]
[EnableRateLimiting(AuthorizationSetup.AuthRateLimitPolicy)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
public sealed class AuthController(AuthService auth, UserService users) : ApiControllerBase
{
    public const string BootstrapTokenHeader = "X-Bootstrap-Token";

    /// <summary>Returns a 15-minute access token and a single-use refresh token.</summary>
    [HttpPost("login")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    public Task<TokenResponse> Login(LoginRequest request, CancellationToken cancellationToken)
        => auth.LoginAsync(request, cancellationToken);

    /// <summary>Exchanges a refresh token for a new pair. Re-using an old refresh token signs the session out.</summary>
    [HttpPost("refresh")]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    public Task<TokenResponse> Refresh(RefreshTokenRequest request, CancellationToken cancellationToken)
        => auth.RefreshAsync(request, cancellationToken);

    /// <summary>Revokes the session the refresh token belongs to.</summary>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        await auth.LogoutAsync(request, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Creates the first Coordinator of a food bank without users. Needs the X-Bootstrap-Token header to equal the
    /// configured Auth:BootstrapToken; disabled when that setting is empty (docs/runbook.md).
    /// </summary>
    [HttpPost("bootstrap")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Bootstrap(
        BootstrapCoordinatorRequest request,
        [FromHeader(Name = BootstrapTokenHeader)] string? bootstrapToken,
        CancellationToken cancellationToken)
    {
        var user = await users.BootstrapCoordinatorAsync(request, bootstrapToken, cancellationToken);
        return Created($"{Request.PathBase}/api/v1/users/{user.Id}", user);
    }
}
