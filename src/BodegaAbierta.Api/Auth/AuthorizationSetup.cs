using System.Text;
using System.Threading.RateLimiting;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BodegaAbierta.Api.Auth;

/// <summary>Named authorization policies, one per group of roles. Every endpoint names one (or AllowAnonymous).</summary>
internal static class AuthPolicies
{
    /// <summary>Warehouse staff and coordinators: day-to-day operation of the warehouse.</summary>
    public const string Staff = nameof(Staff);

    /// <summary>Coordinators only: approvals, users, audit log, storage locations.</summary>
    public const string Coordinator = nameof(Coordinator);

    /// <summary>Staff, coordinators and donors: the impact report.</summary>
    public const string ImpactReaders = nameof(ImpactReaders);

    /// <summary>Donors only: their own donations.</summary>
    public const string DonorPortal = nameof(DonorPortal);
}

internal static class AuthorizationSetup
{
    /// <summary>Forwards to JWT when the request has a Bearer token, otherwise to the dev-only header scheme.</summary>
    public const string SelectorScheme = "BodegaAbierta";

    /// <summary>Rate limit for /auth: slows down password guessing from one address.</summary>
    public const string AuthRateLimitPolicy = "auth";

    public const int AuthRequestsPerMinute = 20;

    public static WebApplicationBuilder AddBodegaAuthentication(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var environment = builder.Environment;

        services.AddOptions<JwtOptions>()
            .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
            .PostConfigure(jwt =>
            {
                // A developer without user-secrets still gets a working API: a random key per process, so
                // tokens stop working after a restart. Every other environment must configure a real key.
                if (string.IsNullOrEmpty(jwt.SigningKey) && environment.IsDevelopment())
                {
                    jwt.SigningKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));
                }
            })
            .Validate(jwt => Encoding.UTF8.GetByteCount(jwt.SigningKey) >= JwtOptions.MinimumSigningKeyBytes,
                $"Auth:Jwt:SigningKey must be at least {JwtOptions.MinimumSigningKeyBytes} bytes (set it with user-secrets or Auth__Jwt__SigningKey).")
            .Validate(jwt => jwt.AccessTokenMinutes is > 0 and <= 60, "Auth:Jwt:AccessTokenMinutes must be between 1 and 60.")
            .ValidateOnStart();

        services.Configure<AuthOptions>(builder.Configuration.GetSection(AuthOptions.SectionName));
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddSingleton<Application.Auth.IPasswordHasher, AspNetPasswordHasher>();

        services
            .AddAuthentication(SelectorScheme)
            .AddPolicyScheme(SelectorScheme, "Bearer token or dev headers", options =>
                options.ForwardDefaultSelector = context =>
                    DevHeaderAuthenticationHandler.IsEnabledIn(environment)
                    && !context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                        ? DevHeaderAuthenticationHandler.SchemeName
                        : JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer()
            // Development/Testing only: X-User-Id / X-User-Roles headers (no-op in any other environment).
            .AddScheme<AuthenticationSchemeOptions, DevHeaderAuthenticationHandler>(DevHeaderAuthenticationHandler.SchemeName, null);

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false; // keep "sub" and "role" as they are in the token
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = JwtAccessTokenIssuer.CreateKey(jwt),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    NameClaimType = BodegaClaims.Subject,
                    RoleClaimType = BodegaClaims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };
            });

        services.AddAuthorizationBuilder()
            // Fail closed: an endpoint that forgets [Authorize] still requires a signed-in user.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AuthPolicies.Staff, policy => policy.RequireRole(Roles.Warehouse, Roles.Coordinator))
            .AddPolicy(AuthPolicies.Coordinator, policy => policy.RequireRole(Roles.Coordinator))
            .AddPolicy(AuthPolicies.ImpactReaders, policy => policy.RequireRole(Roles.Warehouse, Roles.Coordinator, Roles.Donor))
            .AddPolicy(AuthPolicies.DonorPortal, policy => policy.RequireRole(Roles.Donor));

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(AuthRateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = AuthRequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
        });

        return builder;
    }
}
