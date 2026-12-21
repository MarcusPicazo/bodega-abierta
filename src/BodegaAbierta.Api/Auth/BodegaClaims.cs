namespace BodegaAbierta.Api.Auth;

/// <summary>Claim names in the access token. No personal data (name, email) goes in the token.</summary>
public static class BodegaClaims
{
    /// <summary>The user id (UUID). It is also the "actor" in audit entries and approvals.</summary>
    public const string Subject = "sub";

    public const string Role = "role";

    /// <summary>The only food bank the user belongs to.</summary>
    public const string FoodBankId = Tenancy.HttpTenantContext.ClaimType;
}
