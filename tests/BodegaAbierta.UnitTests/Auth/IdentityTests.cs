using System.Security.Claims;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Api.Tenancy;
using BodegaAbierta.Application;
using BodegaAbierta.Application.Auth;
using BodegaAbierta.Domain.Identity;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BodegaAbierta.UnitTests.Auth;

public sealed class UserAccountTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Email_is_kept_as_typed_and_normalized_for_sign_in()
    {
        var user = new UserAccount(Guid.NewGuid(), "  Ana.Lopez@Example.org ", " Ana ", UserRole.Warehouse, Now);

        user.Email.Should().Be("Ana.Lopez@Example.org");
        user.NormalizedEmail.Should().Be("ANA.LOPEZ@EXAMPLE.ORG");
        user.DisplayName.Should().Be("Ana");
        user.IsActive.Should().BeTrue();
        user.PasswordHash.Should().BeEmpty();
    }

    [Fact]
    public void A_user_needs_a_food_bank()
    {
        var act = () => new UserAccount(Guid.Empty, "a@example.org", "Ana", UserRole.Warehouse, Now);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void An_unknown_role_is_rejected()
    {
        var act = () => new UserAccount(Guid.NewGuid(), "a@example.org", "Ana", (UserRole)42, Now);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Role_names_match_the_role_claims_the_api_checks()
    {
        Enum.GetNames<UserRole>().Should().BeEquivalentTo(
            [Application.Abstractions.Roles.Warehouse, Application.Abstractions.Roles.Coordinator, Application.Abstractions.Roles.Donor]);
    }
}

public sealed class RefreshTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static RefreshToken NewToken()
    {
        var user = new UserAccount(Guid.NewGuid(), "a@example.org", "Ana", UserRole.Warehouse, Now);
        return new RefreshToken(user, RefreshTokenValue.Hash("value"), Guid.NewGuid(), Now, Now.AddDays(14));
    }

    [Fact]
    public void A_token_expires_at_its_expiry_instant()
    {
        var token = NewToken();

        token.IsExpiredAt(Now.AddDays(14).AddTicks(-1)).Should().BeFalse();
        token.IsExpiredAt(Now.AddDays(14)).Should().BeTrue();
    }

    [Fact]
    public void Revoking_twice_keeps_the_first_revocation()
    {
        var token = NewToken();
        var replacement = Guid.NewGuid();

        token.Revoke(Now.AddMinutes(1), replacement);
        token.Revoke(Now.AddMinutes(5));

        token.IsRevoked.Should().BeTrue();
        token.RevokedAt.Should().Be(Now.AddMinutes(1));
        token.ReplacedByTokenId.Should().Be(replacement);
    }

    [Fact]
    public void A_token_cannot_expire_before_it_is_created()
    {
        var user = new UserAccount(Guid.NewGuid(), "a@example.org", "Ana", UserRole.Warehouse, Now);
        var act = () => new RefreshToken(user, "hash", Guid.NewGuid(), Now, Now);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Token_values_are_random_and_only_their_hash_is_comparable()
    {
        var a = RefreshTokenValue.NewValue();
        var b = RefreshTokenValue.NewValue();

        a.Should().NotBe(b);
        a.Length.Should().BeGreaterThanOrEqualTo(43); // 32 random bytes in base64url
        RefreshTokenValue.Hash(a).Should().HaveLength(RefreshToken.TokenHashLength).And.Be(RefreshTokenValue.Hash(a));
        RefreshTokenValue.Hash(a).Should().NotBe(RefreshTokenValue.Hash(b));
    }
}

public sealed class JwtAccessTokenIssuerTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static readonly JwtOptions Options = new()
    {
        SigningKey = "unit-tests-only-signing-key-0123456789abcdef",
        AccessTokenMinutes = 15,
    };

    [Fact]
    public async Task The_token_carries_the_user_role_and_food_bank_and_no_personal_data()
    {
        var user = new UserAccount(Guid.NewGuid(), "ana@example.org", "Ana López", UserRole.Coordinator, Now);
        var issued = new JwtAccessTokenIssuer(Microsoft.Extensions.Options.Options.Create(Options)).Issue(user, Now);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(issued.Token, new TokenValidationParameters
        {
            ValidIssuer = Options.Issuer,
            ValidAudience = Options.Audience,
            IssuerSigningKey = JwtAccessTokenIssuer.CreateKey(Options),
        });

        result.IsValid.Should().BeTrue(result.Exception?.Message);
        result.Claims[BodegaClaims.Subject].Should().Be(user.Id.ToString());
        result.Claims[BodegaClaims.Role].Should().Be("Coordinator");
        result.Claims[BodegaClaims.FoodBankId].Should().Be(user.FoodBankId.ToString());
        issued.Token.Should().NotContain("ana@example.org");
        issued.ExpiresAt.Should().Be(Now.AddMinutes(15));
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_rejected()
    {
        var user = new UserAccount(Guid.NewGuid(), "ana@example.org", "Ana", UserRole.Warehouse, Now);
        var issued = new JwtAccessTokenIssuer(Microsoft.Extensions.Options.Options.Create(Options)).Issue(user, Now);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(issued.Token, new TokenValidationParameters
        {
            ValidIssuer = Options.Issuer,
            ValidAudience = Options.Audience,
            IssuerSigningKey = JwtAccessTokenIssuer.CreateKey(new JwtOptions { SigningKey = "a-completely-different-key-0123456789abcdef" }),
        });

        result.IsValid.Should().BeFalse();
    }
}

public sealed class PasswordHasherTests
{
    [Fact]
    public void A_hash_verifies_only_the_original_password()
    {
        var hasher = new AspNetPasswordHasher();

        var hash = hasher.Hash("una-contraseña-larga");

        hash.Should().NotContain("una-contraseña-larga");
        hasher.Verify(hash, "una-contraseña-larga").Should().BeTrue();
        hasher.Verify(hash, "otra-contraseña-larga").Should().BeFalse();
        hasher.Verify(string.Empty, "una-contraseña-larga").Should().BeFalse();
    }
}

public sealed class TenantClaimGuardTests
{
    private static DefaultHttpContext Context(string? claim, string? header)
    {
        var context = new DefaultHttpContext();
        var claims = claim is null ? [] : new[] { new Claim(BodegaClaims.FoodBankId, claim) };
        context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "test"));
        if (header is not null)
        {
            context.Request.Headers[HttpTenantContext.HeaderName] = header;
        }

        return context;
    }

    [Fact]
    public void Same_food_bank_in_claim_and_header_passes()
    {
        var id = Guid.NewGuid().ToString();

        TenantClaimGuardMiddleware.IsMismatch(Context(id, id)).Should().BeFalse();
    }

    [Fact]
    public void A_header_for_another_food_bank_is_a_mismatch()
        => TenantClaimGuardMiddleware.IsMismatch(Context(Guid.NewGuid().ToString(), Guid.NewGuid().ToString())).Should().BeTrue();

    [Fact]
    public void A_header_that_is_not_an_id_is_a_mismatch()
        => TenantClaimGuardMiddleware.IsMismatch(Context(Guid.NewGuid().ToString(), "banco-b")).Should().BeTrue();

    [Fact]
    public void No_header_is_not_a_mismatch()
        => TenantClaimGuardMiddleware.IsMismatch(Context(Guid.NewGuid().ToString(), null)).Should().BeFalse();

    [Fact]
    public void Users_without_a_food_bank_claim_are_not_checked()
        => TenantClaimGuardMiddleware.IsMismatch(Context(null, Guid.NewGuid().ToString())).Should().BeFalse();

    [Fact]
    public void Anonymous_requests_are_not_checked()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[HttpTenantContext.HeaderName] = Guid.NewGuid().ToString();

        TenantClaimGuardMiddleware.IsMismatch(context).Should().BeFalse();
    }
}

public sealed class AuthValidatorTests
{
    private static IValidator<T> Validator<T>()
        => new ServiceCollection().AddApplication().BuildServiceProvider().GetRequiredService<IValidator<T>>();

    [Fact]
    public void A_new_user_needs_a_valid_email_and_a_long_password()
    {
        var result = Validator<CreateUserRequest>().Validate(new CreateUserRequest("no-es-un-correo", "Ana", "corta", UserRole.Warehouse));

        result.Errors.Select(e => e.PropertyName).Should().BeEquivalentTo(["email", "password"]);
    }

    [Fact]
    public void A_valid_new_user_passes()
        => Validator<CreateUserRequest>().Validate(new CreateUserRequest("ana@example.org", "Ana", "una-contraseña-larga", UserRole.Donor))
            .IsValid.Should().BeTrue();

    [Fact]
    public void An_unknown_role_is_invalid()
        => Validator<CreateUserRequest>().Validate(new CreateUserRequest("ana@example.org", "Ana", "una-contraseña-larga", (UserRole)9))
            .Errors.Should().ContainSingle().Which.PropertyName.Should().Be("role");

    [Fact]
    public void Login_needs_email_and_password()
        => Validator<LoginRequest>().Validate(new LoginRequest("", "")).Errors.Should().HaveCount(2);
}
