using BodegaAbierta.Domain.Common;

namespace BodegaAbierta.Domain.Identity;

/// <summary>
/// A long-lived token that buys a new short-lived access token. Only its SHA-256 hash is stored, so a copy of
/// the database cannot be used to sign in. Each use rotates it: the old one is revoked and points to its
/// replacement. All tokens descended from one login share a <see cref="FamilyId"/>; presenting an already
/// rotated token means it was stolen or replayed, and the whole family is revoked.
/// </summary>
public sealed class RefreshToken : Entity, ITenantOwned
{
    /// <summary>Hex SHA-256: 64 characters.</summary>
    public const int TokenHashLength = 64;

    private RefreshToken() { } // EF Core

    public RefreshToken(UserAccount user, string tokenHash, Guid familyId, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);
        if (familyId == Guid.Empty)
        {
            throw new ArgumentException("A token family is required.", nameof(familyId));
        }

        if (expiresAt <= createdAt)
        {
            throw new ArgumentException("A refresh token must expire after it is created.", nameof(expiresAt));
        }

        FoodBankId = user.FoodBankId;
        UserAccountId = user.Id;
        TokenHash = tokenHash;
        FamilyId = familyId;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public Guid FoodBankId { get; private set; }

    public Guid UserAccountId { get; private set; }

    public string TokenHash { get; private set; } = string.Empty;

    public Guid FamilyId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>The token issued when this one was used; null if it was revoked without a replacement.</summary>
    public Guid? ReplacedByTokenId { get; private set; }

    public bool IsRevoked => RevokedAt is not null;

    public bool IsExpiredAt(DateTimeOffset now) => now >= ExpiresAt;

    /// <summary>Idempotent: a token already revoked keeps its first revocation time and replacement.</summary>
    public void Revoke(DateTimeOffset at, Guid? replacedByTokenId = null)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = at;
        ReplacedByTokenId = replacedByTokenId;
    }
}
