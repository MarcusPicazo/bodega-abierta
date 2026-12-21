using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BodegaAbierta.Api.Auth;
using BodegaAbierta.Api.Tenancy;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Domain.FoodBanks;
using BodegaAbierta.Domain.Locations;

namespace BodegaAbierta.IntegrationTests.Infrastructure;

/// <summary>A food bank seeded for one test, plus an HttpClient that sends its X-FoodBank-Id.</summary>
public sealed record TestTenant(Guid FoodBankId, Guid StorageLocationId, HttpClient Client);

/// <summary>Base for HTTP-level tests: one in-memory API per test, talking to the Testcontainers SQL Server.</summary>
public abstract class ApiTestBase(SqlServerFixture sql) : IAsyncLifetime
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    protected BodegaApiFactory Factory { get; } = new(sql);

    protected SqlServerFixture Sql { get; } = sql;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected async Task<TestTenant> CreateTenantAsync()
    {
        var foodBank = new FoodBank($"Banco {Guid.NewGuid():N}");
        var location = new StorageLocation(foodBank.Id, "A-01", "Anaquel seco 1", StorageType.Dry);

        await using (var db = Sql.CreateDbContext(foodBankId: null))
        {
            db.FoodBanks.Add(foodBank);
            db.StorageLocations.Add(location);
            await db.SaveChangesAsync(Ct);
        }

        // The default client is a dev-header user with every staff role, so tests about other behavior are not
        // about authorization. Authorization itself is covered in AuthEndpointsTests and AuthorizationMatrixTests.
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add(HttpTenantContext.HeaderName, foodBank.Id.ToString());
        client.DefaultRequestHeaders.Add(DevHeaderAuthenticationHandler.UserIdHeader, "pruebas");
        client.DefaultRequestHeaders.Add(DevHeaderAuthenticationHandler.RolesHeader, $"{Roles.Warehouse},{Roles.Coordinator}");
        return new TestTenant(foodBank.Id, location.Id, client);
    }

    /// <summary>
    /// A client for the same food bank acting as a specific (dev-header) user. Without roles the user is warehouse
    /// staff (<see cref="Roles.Warehouse"/>).
    /// </summary>
    protected HttpClient CreateClientAs(TestTenant tenant, string userId, params string[] roles)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add(HttpTenantContext.HeaderName, tenant.FoodBankId.ToString());
        client.DefaultRequestHeaders.Add(DevHeaderAuthenticationHandler.UserIdHeader, userId);
        client.DefaultRequestHeaders.Add(
            DevHeaderAuthenticationHandler.RolesHeader, string.Join(",", roles.Length > 0 ? roles : new[] { Roles.Warehouse }));
        return client;
    }

    /// <summary>A signed-in staff user (dev headers) that sends no X-FoodBank-Id.</summary>
    protected HttpClient CreateClientWithoutFoodBank()
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Add(DevHeaderAuthenticationHandler.UserIdHeader, "pruebas");
        client.DefaultRequestHeaders.Add(DevHeaderAuthenticationHandler.RolesHeader, Roles.Warehouse);
        return client;
    }

    /// <summary>Sends a request with an If-Match header (null = omit it).</summary>
    protected static Task<HttpResponseMessage> SendWithIfMatchAsync(
        HttpClient client, HttpMethod method, string url, string? etag, object? body = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        if (etag is not null)
        {
            request.Headers.IfMatch.Add(System.Net.Http.Headers.EntityTagHeaderValue.Parse(etag));
        }

        return client.SendAsync(request, Ct);
    }

    protected static async Task<T> ReadAsync<T>(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;

    protected static Task<HttpResponseMessage> PostAsync<T>(HttpClient client, string url, T body)
        => client.PostAsJsonAsync(url, body, Json, Ct);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
