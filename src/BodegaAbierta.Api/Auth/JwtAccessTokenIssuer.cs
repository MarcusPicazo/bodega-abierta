using System.Security.Claims;
using System.Text;
using BodegaAbierta.Application.Auth;
using BodegaAbierta.Domain.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BodegaAbierta.Api.Auth;

/// <summary>Signs short-lived JWT access tokens (HMAC-SHA256) with the user's id, role and food bank.</summary>
internal sealed class JwtAccessTokenIssuer(IOptions<JwtOptions> options) : IAccessTokenIssuer
{
    public IssuedAccessToken Issue(UserAccount user, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(user);
        var jwt = options.Value;
        var expiresAt = now.AddMinutes(jwt.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(CreateKey(jwt), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(BodegaClaims.Subject, user.Id.ToString()),
                new Claim(BodegaClaims.Role, user.Role.ToString()),
                new Claim(BodegaClaims.FoodBankId, user.FoodBankId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            ]),
        };

        return new IssuedAccessToken(new JsonWebTokenHandler().CreateToken(descriptor), expiresAt);
    }

    public static SymmetricSecurityKey CreateKey(JwtOptions jwt)
    {
        ArgumentNullException.ThrowIfNull(jwt);
        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey));
    }
}
