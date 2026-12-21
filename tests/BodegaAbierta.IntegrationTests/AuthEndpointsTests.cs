using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BodegaAbierta.Api.Controllers.V1;
using BodegaAbierta.Api.Tenancy;
using BodegaAbierta.Application.Auth;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Domain.Identity;
using BodegaAbierta.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.IntegrationTests;

/// <summary>Base for tests that sign in for real: bootstrap a Coordinator, log in, create users, use Bearer tokens.</summary>
public abstract class JwtTestBase(SqlServerFixture sql) : ApiTestBase(sql)
{
    protected const string Password = "una-contraseña-larga-de-prueba";

    protected static string NewEmail(string who) => $"{who}.{Guid.NewGuid():N}@example.org";

    protected async Task<UserResponse> BootstrapAsync(TestTenant tenant, string email)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        using var client = Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap")
        {
            Content = JsonContent.Create(new BootstrapCoordinatorRequest(tenant.FoodBankId, email, "Coordinadora de prueba", Password), options: Json),
        };
        request.Headers.Add(AuthController.BootstrapTokenHeader, BodegaApiFactory.TestBootstrapToken);

        var response = await client.SendAsync(request, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<UserResponse>(response);
    }

    protected async Task<HttpResponseMessage> LoginAsync(string email, string password = Password)
    {
        using var client = Factory.CreateClient();
        return await PostAsync(client, "/api/v1/auth/login", new LoginRequest(email, password));
    }

    protected async Task<TokenResponse> TokensAsync(string email)
    {
        var response = await LoginAsync(email);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<TokenResponse>(response);
    }

    /// <summary>A client that authenticates with the access token and names its own food bank in the header.</summary>
    protected HttpClient BearerClient(TokenResponse tokens, Guid? foodBankHeader = null)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        client.DefaultRequestHeaders.Add(HttpTenantContext.HeaderName, (foodBankHeader ?? tokens.User.FoodBankId).ToString());
        return client;
    }

    /// <summary>A food bank with a signed-in Coordinator.</summary>
    protected async Task<(TestTenant Tenant, TokenResponse Coordinator)> CreateBankWithCoordinatorAsync()
    {
        var tenant = await CreateTenantAsync();
        var email = NewEmail("coordinadora");
        await BootstrapAsync(tenant, email);
        return (tenant, await TokensAsync(email));
    }

    protected async Task<TokenResponse> CreateUserAndSignInAsync(TokenResponse coordinator, UserRole role)
    {
        using var client = BearerClient(coordinator);
        var email = NewEmail(role.ToString().ToUpperInvariant());
        var response = await PostAsync(client, "/api/v1/users", new CreateUserRequest(email, $"Usuario {role}", Password, role));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await TokensAsync(email);
    }
}

/// <summary>Prompt 7: JWT sign-in, rotating refresh tokens, bootstrap and the tenant claim guard.</summary>
public sealed class AuthEndpointsTests(SqlServerFixture sql) : JwtTestBase(sql)
{
    [Fact]
    public async Task Login_returns_tokens_that_open_the_api_for_the_users_food_bank()
    {
        var (tenant, coordinator) = await CreateBankWithCoordinatorAsync();

        coordinator.User.FoodBankId.Should().Be(tenant.FoodBankId);
        coordinator.User.Role.Should().Be(UserRole.Coordinator);
        coordinator.AccessTokenExpiresAt.Should().BeAfter(DateTimeOffset.UtcNow);
        coordinator.RefreshTokenExpiresAt.Should().BeAfter(coordinator.AccessTokenExpiresAt);

        using var client = BearerClient(coordinator);
        var users = await client.GetFromJsonAsync<List<UserResponse>>("/api/v1/users", Json, Ct);
        users!.Should().ContainSingle().Which.Id.Should().Be(coordinator.User.Id);
        (await client.GetAsync(new Uri("/api/v1/donors", UriKind.Relative), Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Email_is_case_insensitive_at_login()
    {
        var tenant = await CreateTenantAsync();
        var email = NewEmail("ana");
        await BootstrapAsync(tenant, email);

        var response = await LoginAsync($"  {email.ToUpperInvariant()} ");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_same_401()
    {
        var tenant = await CreateTenantAsync();
        var email = NewEmail("ana");
        await BootstrapAsync(tenant, email);

        var wrongPassword = await LoginAsync(email, "otra-contraseña-equivocada");
        var unknownEmail = await LoginAsync(NewEmail("nadie"));

        wrongPassword.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        unknownEmail.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await wrongPassword.Content.ReadAsStringAsync(Ct)).Should().Contain(AuthService.InvalidCredentials);
        (await unknownEmail.Content.ReadAsStringAsync(Ct)).Should().Contain(AuthService.InvalidCredentials);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_replaying_the_old_one_revokes_the_session()
    {
        var (_, first) = await CreateBankWithCoordinatorAsync();
        using var client = Factory.CreateClient();

        var rotated = await PostAsync(client, "/api/v1/auth/refresh", new RefreshTokenRequest(first.RefreshToken));
        rotated.StatusCode.Should().Be(HttpStatusCode.OK);
        var second = await ReadAsync<TokenResponse>(rotated);
        second.RefreshToken.Should().NotBe(first.RefreshToken);

        // Replaying the first (already rotated) token is treated as theft: 401, and the new one dies too.
        var replay = await PostAsync(client, "/api/v1/auth/refresh", new RefreshTokenRequest(first.RefreshToken));
        replay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var afterReplay = await PostAsync(client, "/api/v1/auth/refresh", new RefreshTokenRequest(second.RefreshToken));
        afterReplay.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Only_the_hash_of_a_refresh_token_is_stored()
    {
        var (tenant, tokens) = await CreateBankWithCoordinatorAsync();

        await using var db = Sql.CreateDbContext(tenant.FoodBankId);
        var stored = await db.RefreshTokens.SingleAsync(t => t.UserAccountId == tokens.User.Id, Ct);
        stored.TokenHash.Should().Be(RefreshTokenValue.Hash(tokens.RefreshToken)).And.NotBe(tokens.RefreshToken);
        var user = await db.UserAccounts.SingleAsync(u => u.Id == tokens.User.Id, Ct);
        user.PasswordHash.Should().NotContain(Password);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var (_, tokens) = await CreateBankWithCoordinatorAsync();
        using var client = Factory.CreateClient();

        var logout = await PostAsync(client, "/api/v1/auth/logout", new RefreshTokenRequest(tokens.RefreshToken));
        var refresh = await PostAsync(client, "/api/v1/auth/refresh", new RefreshTokenRequest(tokens.RefreshToken));

        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        refresh.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_token_of_bank_a_with_the_header_of_bank_b_gets_403_and_reads_nothing()
    {
        var (_, coordinatorA) = await CreateBankWithCoordinatorAsync();
        var bankB = await CreateTenantAsync();
        await PostAsync(bankB.Client, "/api/v1/donors", new CreateDonorRequest("Donante del banco B", Domain.Donors.DonorType.Business, null, null));

        using var client = BearerClient(coordinatorA, foodBankHeader: bankB.FoodBankId);
        var response = await client.GetAsync(new Uri("/api/v1/donors", UriKind.Relative), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var text = await response.Content.ReadAsStringAsync(Ct);
        text.Should().NotContain("Donante del banco B");
        using var body = JsonDocument.Parse(text);
        body.RootElement.GetProperty("code").GetString().Should().Be(TenantClaimGuardMiddleware.MismatchCode);
    }

    [Fact]
    public async Task Users_are_created_in_the_coordinators_food_bank_only()
    {
        var (tenantA, coordinatorA) = await CreateBankWithCoordinatorAsync();
        var warehouse = await CreateUserAndSignInAsync(coordinatorA, UserRole.Warehouse);

        warehouse.User.FoodBankId.Should().Be(tenantA.FoodBankId);
        warehouse.User.Role.Should().Be(UserRole.Warehouse);
    }

    [Fact]
    public async Task A_duplicate_email_returns_409_even_across_food_banks()
    {
        var (_, coordinatorA) = await CreateBankWithCoordinatorAsync();
        var (_, coordinatorB) = await CreateBankWithCoordinatorAsync();
        using var clientB = BearerClient(coordinatorB);

        var response = await PostAsync(clientB, "/api/v1/users",
            new CreateUserRequest(coordinatorA.User.Email, "Otra persona", Password, UserRole.Warehouse));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Short_passwords_are_rejected_with_400()
    {
        var (_, coordinator) = await CreateBankWithCoordinatorAsync();
        using var client = BearerClient(coordinator);

        var response = await PostAsync(client, "/api/v1/users", new CreateUserRequest(NewEmail("x"), "X", "corta", UserRole.Warehouse));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Bootstrap_needs_the_token_and_works_only_once_per_food_bank()
    {
        var tenant = await CreateTenantAsync();
        using var client = Factory.CreateClient();
        var body = new BootstrapCoordinatorRequest(tenant.FoodBankId, NewEmail("x"), "X", Password);

        using var withoutToken = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap") { Content = JsonContent.Create(body, options: Json) };
        (await client.SendAsync(withoutToken, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var wrongToken = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap") { Content = JsonContent.Create(body, options: Json) };
        wrongToken.Headers.Add(AuthController.BootstrapTokenHeader, "not-the-token");
        (await client.SendAsync(wrongToken, Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await BootstrapAsync(tenant, NewEmail("primera"));

        using var second = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/bootstrap") { Content = JsonContent.Create(body, options: Json) };
        second.Headers.Add(AuthController.BootstrapTokenHeader, BodegaApiFactory.TestBootstrapToken);
        var response = await client.SendAsync(second, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("auth.bootstrap_not_allowed");
    }

    [Fact]
    public async Task Users_and_tokens_never_reach_the_audit_log()
    {
        var (tenant, coordinator) = await CreateBankWithCoordinatorAsync();
        await CreateUserAndSignInAsync(coordinator, UserRole.Warehouse);

        await using var db = Sql.CreateDbContext(tenant.FoodBankId);
        var types = await db.AuditEntries.Select(e => e.EntityType).Distinct().ToListAsync(Ct);
        types.Should().NotContain(new[] { nameof(UserAccount), nameof(RefreshToken) });
    }

    [Fact]
    public async Task An_invalid_bearer_token_gets_401()
    {
        using var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not.a.jwt");

        var response = await client.GetAsync(new Uri("/api/v1/donors", UriKind.Relative), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
