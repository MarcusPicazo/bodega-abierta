namespace BodegaAbierta.Api.Auth;

/// <summary>
/// Access token settings (configuration section <c>Auth:Jwt</c>). The signing key is a secret: set it with
/// <c>dotnet user-secrets</c> or the <c>Auth__Jwt__SigningKey</c> environment variable, never in a file in git.
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Auth:Jwt";

    /// <summary>HMAC-SHA256 needs at least 256 bits: 32 bytes of UTF-8.</summary>
    public const int MinimumSigningKeyBytes = 32;

    public string Issuer { get; set; } = "bodega-abierta";

    public string Audience { get; set; } = "bodega-abierta-api";

    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Short on purpose: a stolen access token is useful only until it expires.</summary>
    public int AccessTokenMinutes { get; set; } = 15;
}
