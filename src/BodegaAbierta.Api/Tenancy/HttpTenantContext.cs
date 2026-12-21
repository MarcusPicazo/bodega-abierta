using BodegaAbierta.Application.Abstractions;

namespace BodegaAbierta.Api.Tenancy;

/// <summary>Resolves the current food bank from the incoming HTTP request.</summary>
internal sealed class HttpTenantContext(IHttpContextAccessor httpContextAccessor) : ITenantContext
{
    public const string HeaderName = "X-FoodBank-Id";
    public const string ClaimType = "food_bank_id";

    public Guid? FoodBankId => Resolve(httpContextAccessor.HttpContext);

    private static Guid? Resolve(HttpContext? httpContext)
    {
        if (httpContext is null)
        {
            return null;
        }

        // TODO(Marcus): authentication exists now (JWT, food bank in the "food_bank_id" claim) and
        // TenantClaimGuardMiddleware already rejects a header that differs from the claim with 403. What is
        // still missing is that the claim *resolves* the tenant, so a signed-in client does not need to send
        // the header at all. Read httpContext.User.FindFirst(ClaimType) (ClaimType equals
        // BodegaClaims.FoodBankId); if it holds a valid, non-empty Guid return it and ignore the header; keep
        // the header only for dev-header users, who have no claim. Add a test in HttpTenantContextTests
        // proving "claim beats header", and one in AuthEndpointsTests where a JWT request without the
        // header gets 200 instead of 400.

        return httpContext.Request.Headers.TryGetValue(HeaderName, out var values)
            && Guid.TryParse(values.ToString(), out var foodBankId)
            && foodBankId != Guid.Empty
                ? foodBankId
                : null;
    }
}
