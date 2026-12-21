using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Domain.Identity;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BodegaAbierta.Application.Auth;

/// <summary>
/// Sign in, refresh and sign out. These run before the request has a food bank (the user is not known yet,
/// or their access token has expired), so the lookups below bypass the tenant query filter on purpose: each
/// one finds a single row by a globally unique value (email, token hash) and the food bank then comes from
/// that row, never from the client.
/// </summary>
public sealed class AuthService(
    IBodegaDbContext db,
    IPasswordHasher passwordHasher,
    IAccessTokenIssuer accessTokens,
    TimeProvider timeProvider,
    IOptions<AuthOptions> options,
    IValidator<LoginRequest> loginValidator,
    IValidator<RefreshTokenRequest> refreshValidator)
{
    /// <summary>Same message for an unknown email, a wrong password and an inactive user: no account enumeration.</summary>
    public const string InvalidCredentials = "Invalid email or password.";

    public const string InvalidRefreshToken = "The refresh token is invalid or expired. Sign in again.";

    private static readonly string[] TenantFilter = [IBodegaDbContext.TenantQueryFilterName];

    public async Task<TokenResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await loginValidator.ValidateAndThrowAsync(request, cancellationToken);

        var email = UserAccount.NormalizeEmail(request.Email);

        // Tenant filter bypassed on purpose: sign-in is what tells us the food bank (see class remarks).
        var user = await db.UserAccounts.IgnoreQueryFilters(TenantFilter)
            .FirstOrDefaultAsync(u => u.NormalizedEmail == email, cancellationToken);

        if (user is null)
        {
            // Spend the same time as a real check, so response times do not reveal which emails exist.
            _ = passwordHasher.Hash(request.Password);
            throw new UnauthenticatedException(InvalidCredentials);
        }

        if (!passwordHasher.Verify(user.PasswordHash, request.Password) || !user.IsActive)
        {
            throw new UnauthenticatedException(InvalidCredentials);
        }

        var now = timeProvider.GetUtcNow();
        user.RecordLogin(now);
        var response = Issue(user, Guid.CreateVersion7(), now, out _);
        await db.SaveChangesAsync(cancellationToken);
        return response;
    }

    /// <summary>
    /// Rotates the refresh token: the presented one is revoked and a new one (same family) is issued. A token
    /// that was already rotated is a replay: the whole family is revoked and the caller must sign in again.
    /// </summary>
    public async Task<TokenResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await refreshValidator.ValidateAndThrowAsync(request, cancellationToken);

        var now = timeProvider.GetUtcNow();
        var stored = await FindTokenAsync(request.RefreshToken, cancellationToken)
            ?? throw new UnauthenticatedException(InvalidRefreshToken);

        if (stored.IsRevoked)
        {
            await RevokeFamilyAsync(stored.FamilyId, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            throw new UnauthenticatedException(InvalidRefreshToken);
        }

        if (stored.IsExpiredAt(now))
        {
            throw new UnauthenticatedException(InvalidRefreshToken);
        }

        // Tenant filter bypassed on purpose: the token row already says which user and food bank it is for.
        var user = await db.UserAccounts.IgnoreQueryFilters(TenantFilter)
            .FirstOrDefaultAsync(u => u.Id == stored.UserAccountId, cancellationToken);

        if (user is null || !user.IsActive)
        {
            await RevokeFamilyAsync(stored.FamilyId, now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            throw new UnauthenticatedException(InvalidRefreshToken);
        }

        var response = Issue(user, stored.FamilyId, now, out var replacement);
        stored.Revoke(now, replacement.Id);
        await db.SaveChangesAsync(cancellationToken);
        return response;
    }

    /// <summary>Signs out the session the token belongs to (its whole family). Unknown tokens are ignored.</summary>
    public async Task LogoutAsync(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await refreshValidator.ValidateAndThrowAsync(request, cancellationToken);

        var stored = await FindTokenAsync(request.RefreshToken, cancellationToken);
        if (stored is null)
        {
            return;
        }

        await RevokeFamilyAsync(stored.FamilyId, timeProvider.GetUtcNow(), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private Task<RefreshToken?> FindTokenAsync(string value, CancellationToken cancellationToken)
    {
        var hash = RefreshTokenValue.Hash(value);

        // Tenant filter bypassed on purpose: refreshing happens after the access token (and its food bank
        // claim) expired. The hash is unique, so this finds at most the caller's own token.
        return db.RefreshTokens.IgnoreQueryFilters(TenantFilter)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
    }

    private async Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // Tenant filter bypassed on purpose: same reason as FindTokenAsync; a family belongs to one user.
        var family = await db.RefreshTokens.IgnoreQueryFilters(TenantFilter)
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var token in family)
        {
            token.Revoke(now);
        }
    }

    private TokenResponse Issue(UserAccount user, Guid familyId, DateTimeOffset now, out RefreshToken refreshToken)
    {
        var access = accessTokens.Issue(user, now);
        var value = RefreshTokenValue.NewValue();
        var expiresAt = now.AddDays(options.Value.RefreshTokenDays);
        refreshToken = new RefreshToken(user, RefreshTokenValue.Hash(value), familyId, now, expiresAt);
        db.RefreshTokens.Add(refreshToken);

        return new TokenResponse(access.Token, access.ExpiresAt, value, expiresAt, user.ToResponse());
    }
}
