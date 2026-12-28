using System.Net;
using BodegaAbierta.Domain.Identity;
using BodegaAbierta.IntegrationTests.Infrastructure;

namespace BodegaAbierta.IntegrationTests;

/// <summary>
/// Prompt 7: each role can do what it needs and nothing else. Real JWTs, one food bank. A request that passes
/// authorization may still fail validation (400) or find nothing (404): this only checks the 401/403 line.
/// </summary>
public sealed class AuthorizationMatrixTests(SqlServerFixture sql) : JwtTestBase(sql)
{
    private static readonly (string Method, string Url)[] StaffEndpoints =
    [
        ("GET", "/api/v1/donors"),
        ("GET", "/api/v1/products"),
        ("GET", "/api/v1/storage-locations"),
        ("GET", "/api/v1/inventory-lots"),
        ("GET", "/api/v1/inventory-lots/expiry-alerts"),
        ("GET", "/api/v1/inventory-lots/conflicts"),
        ("POST", "/api/v1/sync/movements"),
        ("GET", "/api/v1/beneficiaries"),
        ("GET", "/api/v1/pickup-slots"),
        ("GET", "/api/v1/policies"),
        ("POST", "/api/v1/donation-intakes"),
        ("POST", "/api/v1/distributions"),
        ("GET", "/api/v1/distributions"),
        ("POST", $"/api/v1/distributions/{Guid.Empty}/pickup"),
        ("POST", "/api/v1/policies/evaluate"),
    ];

    private static readonly (string Method, string Url)[] CoordinatorEndpoints =
    [
        ("GET", "/api/v1/audit-entries"),
        ("GET", "/api/v1/users"),
        ("POST", "/api/v1/users"),
        ("POST", "/api/v1/storage-locations"),
        ("POST", $"/api/v1/policies/{Guid.Empty}/approve"),
        ("POST", $"/api/v1/policies/{Guid.Empty}/reject"),
        ("GET", $"/api/v1/donors/{Guid.Empty}/personal-data"),
        ("POST", $"/api/v1/donors/{Guid.Empty}/anonymize"),
        ("GET", $"/api/v1/beneficiaries/{Guid.Empty}/personal-data"),
        ("POST", $"/api/v1/beneficiaries/{Guid.Empty}/anonymize"),
    ];

    private const string ImpactReport = "/api/v1/reports/impact?from=2026-01-01&to=2026-12-31";

    private static async Task<HttpStatusCode> CallAsync(HttpClient client, string method, string url)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "POST")
        {
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        return (await client.SendAsync(request, Ct)).StatusCode;
    }

    [Fact]
    public async Task Warehouse_staff_operate_the_warehouse_but_not_coordinator_endpoints()
    {
        var (_, coordinator) = await CreateBankWithCoordinatorAsync();
        using var warehouse = BearerClient(await CreateUserAndSignInAsync(coordinator, UserRole.Warehouse));

        foreach (var (method, url) in StaffEndpoints)
        {
            (await CallAsync(warehouse, method, url)).Should().NotBe(HttpStatusCode.Forbidden, $"{method} {url}")
                .And.NotBe(HttpStatusCode.Unauthorized, $"{method} {url}");
        }

        foreach (var (method, url) in CoordinatorEndpoints)
        {
            (await CallAsync(warehouse, method, url)).Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");
        }

        (await CallAsync(warehouse, "GET", ImpactReport)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Coordinators_can_use_every_endpoint()
    {
        var (_, coordinatorTokens) = await CreateBankWithCoordinatorAsync();
        using var coordinator = BearerClient(coordinatorTokens);

        foreach (var (method, url) in StaffEndpoints.Concat(CoordinatorEndpoints))
        {
            (await CallAsync(coordinator, method, url)).Should().NotBe(HttpStatusCode.Forbidden, $"{method} {url}")
                .And.NotBe(HttpStatusCode.Unauthorized, $"{method} {url}");
        }

        (await CallAsync(coordinator, "GET", ImpactReport)).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Donors_only_read_the_impact_report()
    {
        var (_, coordinator) = await CreateBankWithCoordinatorAsync();
        using var donor = BearerClient(await CreateUserAndSignInAsync(coordinator, UserRole.Donor));

        (await CallAsync(donor, "GET", ImpactReport)).Should().Be(HttpStatusCode.OK);
        foreach (var (method, url) in StaffEndpoints.Concat(CoordinatorEndpoints))
        {
            (await CallAsync(donor, method, url)).Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");
        }
    }

    [Fact]
    public async Task Anonymous_requests_get_401_everywhere_except_auth_and_health()
    {
        var tenant = await CreateTenantAsync();
        using var anonymous = Factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add(Api.Tenancy.HttpTenantContext.HeaderName, tenant.FoodBankId.ToString());

        foreach (var (method, url) in StaffEndpoints.Concat(CoordinatorEndpoints).Append(("GET", ImpactReport)))
        {
            (await CallAsync(anonymous, method, url)).Should().Be(HttpStatusCode.Unauthorized, $"{method} {url}");
        }

        (await CallAsync(anonymous, "GET", "/health/live")).Should().Be(HttpStatusCode.OK);
        (await CallAsync(anonymous, "POST", "/api/v1/auth/login")).Should().Be(HttpStatusCode.BadRequest);
    }
}
