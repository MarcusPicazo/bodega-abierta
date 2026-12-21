using BodegaAbierta.Api.Auth;
using Microsoft.AspNetCore.Mvc;

namespace BodegaAbierta.Api.Tenancy;

/// <summary>
/// Runs after authentication. A signed-in user (JWT) belongs to exactly one food bank, written in the
/// <c>food_bank_id</c> claim by the server. If the request also names a food bank in the
/// <c>X-FoodBank-Id</c> header and it is a different one, the request is rejected with 403 before any
/// controller runs, so a client can never choose another tenant by editing a header.
/// </summary>
/// <remarks>
/// Dev-header users (Development/Testing only) carry no food bank claim and are not checked here.
/// </remarks>
internal sealed class TenantClaimGuardMiddleware(RequestDelegate next)
{
    public const string MismatchCode = "tenant.mismatch";

    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problemDetails)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(problemDetails);

        if (IsMismatch(context))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = "The X-FoodBank-Id header does not match the food bank of the signed-in user.",
            };
            problem.Extensions["code"] = MismatchCode;
            await problemDetails.WriteAsync(new ProblemDetailsContext { HttpContext = context, ProblemDetails = problem });
            return;
        }

        await next(context);
    }

    internal static bool IsMismatch(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var claim = context.User.FindFirst(BodegaClaims.FoodBankId)?.Value;
        if (claim is null)
        {
            return false;
        }

        if (!context.Request.Headers.TryGetValue(HttpTenantContext.HeaderName, out var header))
        {
            return false;
        }

        // A claim that is not a valid id is a broken token: treat it as a mismatch rather than trusting the header.
        return !Guid.TryParse(claim, out var fromToken)
            || !Guid.TryParse(header.ToString(), out var fromHeader)
            || fromToken != fromHeader;
    }
}
