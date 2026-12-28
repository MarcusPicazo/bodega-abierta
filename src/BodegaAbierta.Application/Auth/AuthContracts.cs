using BodegaAbierta.Domain.Identity;
using FluentValidation;

namespace BodegaAbierta.Application.Auth;

public sealed record LoginRequest(string Email, string Password);

public sealed record RefreshTokenRequest(string RefreshToken);

/// <param name="DonorId">Only for the Donor role: the donor whose donations this person sees.</param>
public sealed record CreateUserRequest(string Email, string DisplayName, string Password, UserRole Role, Guid? DonorId = null);

/// <summary>Creates the first Coordinator of a food bank that has no users yet (see docs/runbook.md).</summary>
public sealed record BootstrapCoordinatorRequest(Guid FoodBankId, string Email, string DisplayName, string Password);

public sealed record UserResponse(
    Guid Id,
    Guid FoodBankId,
    string Email,
    string DisplayName,
    UserRole Role,
    bool IsActive,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastLoginAt,
    Guid? DonorId);

/// <summary>
/// Returned by login and refresh. Send <see cref="AccessToken"/> as <c>Authorization: Bearer ...</c>; when it
/// expires, exchange <see cref="RefreshToken"/> (single use) for a new pair.
/// </summary>
public sealed record TokenResponse(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt,
    UserResponse User);

/// <summary>A signed access token and when it stops being accepted.</summary>
public sealed record IssuedAccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Port: signs access tokens (implemented in the API with JWT).</summary>
public interface IAccessTokenIssuer
{
    IssuedAccessToken Issue(UserAccount user, DateTimeOffset now);
}

/// <summary>Port: salted, slow password hashing (implemented in the API with ASP.NET Core's PasswordHasher).</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    bool Verify(string passwordHash, string password);
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>How long a refresh token (and so a session without signing in again) lasts.</summary>
    public int RefreshTokenDays { get; set; } = 14;

    /// <summary>
    /// One-time secret that allows <c>POST /api/v1/auth/bootstrap</c> for a food bank with no users. Empty
    /// (the default) disables bootstrapping. Set it only while creating the first Coordinator, then remove it.
    /// </summary>
    public string? BootstrapToken { get; set; }
}

internal static class AuthRules
{
    public const int PasswordMinLength = 12;
    public const int PasswordMaxLength = 128;

    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().MaximumLength(UserAccount.EmailMaxLength).EmailAddress();

    public static IRuleBuilderOptions<T, string> NewPassword<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty()
            .MinimumLength(PasswordMinLength).WithMessage($"The password needs at least {PasswordMinLength} characters.")
            .MaximumLength(PasswordMaxLength);
}

internal sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(UserAccount.EmailMaxLength);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(AuthRules.PasswordMaxLength);
    }
}

internal sealed class RefreshTokenRequestValidator : AbstractValidator<RefreshTokenRequest>
{
    public RefreshTokenRequestValidator() => RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(200);
}

internal sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(UserAccount.DisplayNameMaxLength);
        RuleFor(x => x.Password).NewPassword();
        RuleFor(x => x.Role).IsInEnum();
    }
}

internal sealed class BootstrapCoordinatorRequestValidator : AbstractValidator<BootstrapCoordinatorRequest>
{
    public BootstrapCoordinatorRequestValidator()
    {
        RuleFor(x => x.FoodBankId).NotEmpty();
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(UserAccount.DisplayNameMaxLength);
        RuleFor(x => x.Password).NewPassword();
    }
}

internal static class UserMappings
{
    public static UserResponse ToResponse(this UserAccount user)
        => new(user.Id, user.FoodBankId, user.Email, user.DisplayName, user.Role, user.IsActive, user.CreatedAt, user.LastLoginAt, user.DonorId);
}
