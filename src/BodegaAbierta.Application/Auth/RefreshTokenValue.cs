using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace BodegaAbierta.Application.Auth;

/// <summary>Opaque refresh token values: 256 random bits for the client, a SHA-256 hash for the database.</summary>
public static class RefreshTokenValue
{
    public static string NewValue() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Upper-case hex SHA-256 of the value (64 characters). A fast hash is fine: the value is random, not a password.</summary>
    public static string Hash(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}
