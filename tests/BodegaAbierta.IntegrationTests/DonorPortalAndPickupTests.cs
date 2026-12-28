using System.Net;
using System.Net.Http.Json;
using BodegaAbierta.Application.Auth;
using BodegaAbierta.Application.Beneficiaries;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Application.Distributions;
using BodegaAbierta.Application.DonorPortal;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Application.FoodBanks;
using BodegaAbierta.Application.Intakes;
using BodegaAbierta.Application.Products;
using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.Identity;
using BodegaAbierta.Domain.Products;
using BodegaAbierta.IntegrationTests.Infrastructure;

namespace BodegaAbierta.IntegrationTests;

/// <summary>What the PWA needs besides the core endpoints: pickup list, pickup confirmation and the donor portal.</summary>
public sealed class DonorPortalAndPickupTests(SqlServerFixture sql) : JwtTestBase(sql)
{
    private static readonly string Period =
        $"from={DateTime.UtcNow.AddDays(-2):yyyy-MM-dd}&to={DateTime.UtcNow.AddDays(1):yyyy-MM-dd}";

    private static async Task<T> CreatedAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<T>(response);
    }

    private static Task<DonorResponse> CreateDonorAsync(HttpClient client, string name)
        => CreatedAsync<DonorResponse>(PostAsync(client, "/api/v1/donors", new CreateDonorRequest(name, DonorType.Business, null, null)));

    private static Task<ProductResponse> CreateBeansAsync(HttpClient client)
        => CreatedAsync<ProductResponse>(PostAsync(client, "/api/v1/products",
            new CreateProductRequest("Frijol negro", ProductCategory.Grains, UnitOfMeasure.Kilogram, IsPerishable: false)));

    private static Task<DonationIntakeResponse> DonateAsync(TestTenant tenant, Guid donorId, Guid productId, decimal kg)
        => CreatedAsync<DonationIntakeResponse>(PostAsync(tenant.Client, "/api/v1/donation-intakes",
            new CreateDonationIntakeRequest(donorId, "almacén", null, null, [new(productId, tenant.StorageLocationId, kg, null)])));

    private async Task<HttpClient> SignInDonorAsync(TokenResponse coordinator, Guid? donorId)
    {
        using var client = BearerClient(coordinator);
        var email = NewEmail("donante");
        await CreatedAsync<UserResponse>(PostAsync(client, "/api/v1/users",
            new CreateUserRequest(email, "Contacto del donante", Password, UserRole.Donor, donorId)));
        return BearerClient(await TokensAsync(email));
    }

    [Fact]
    public async Task A_donor_sees_only_their_own_donations()
    {
        var (tenant, coordinator) = await CreateBankWithCoordinatorAsync();
        var mine = await CreateDonorAsync(tenant.Client, "Panadería Ficticia");
        var other = await CreateDonorAsync(tenant.Client, "Mercado Ficticio");
        var beans = await CreateBeansAsync(tenant.Client);
        await DonateAsync(tenant, mine.Id, beans.Id, 12m);
        await DonateAsync(tenant, other.Id, beans.Id, 100m);
        using var donor = await SignInDonorAsync(coordinator, mine.Id);

        var portal = await donor.GetFromJsonAsync<DonorPortalResponse>($"/api/v1/donor-portal?{Period}", Json, Ct);

        portal!.DonorName.Should().Be("Panadería Ficticia");
        portal.KilogramsDonated.Should().Be(12m);
        portal.RationsEquivalent.Should().Be(24);
        portal.Co2eAvoidedKg.Should().Be(30m);
        portal.Donations.Should().ContainSingle().Which.Lines.Should().ContainSingle().Which.ProductName.Should().Be("Frijol negro");
    }

    [Fact]
    public async Task An_unlinked_donor_account_gets_a_clear_code_and_staff_get_403()
    {
        var (_, coordinator) = await CreateBankWithCoordinatorAsync();
        using var donor = await SignInDonorAsync(coordinator, donorId: null);
        using var staff = BearerClient(coordinator);

        var response = await donor.GetAsync($"/api/v1/donor-portal?{Period}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("donor_portal.not_linked");
        (await staff.GetAsync($"/api/v1/donor-portal?{Period}", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_user_cannot_be_linked_to_a_donor_of_another_food_bank_or_with_a_staff_role()
    {
        var (tenant, coordinator) = await CreateBankWithCoordinatorAsync();
        var otherTenant = await CreateTenantAsync();
        var foreign = await CreateDonorAsync(otherTenant.Client, "Ajeno");
        var own = await CreateDonorAsync(tenant.Client, "Propio");
        using var client = BearerClient(coordinator);

        (await PostAsync(client, "/api/v1/users", new CreateUserRequest(NewEmail("a"), "A", Password, UserRole.Donor, foreign.Id)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(client, "/api/v1/users", new CreateUserRequest(NewEmail("b"), "B", Password, UserRole.Warehouse, own.Id)))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Anonymizing_a_donor_closes_their_portal_account()
    {
        var (tenant, coordinator) = await CreateBankWithCoordinatorAsync();
        var donor = await CreateDonorAsync(tenant.Client, "Persona Ficticia");
        using var client = BearerClient(coordinator);
        var email = NewEmail("donante");
        await CreatedAsync<UserResponse>(PostAsync(client, "/api/v1/users",
            new CreateUserRequest(email, "Persona Ficticia", Password, UserRole.Donor, donor.Id)));

        (await SendWithIfMatchAsync(client, HttpMethod.Post, $"/api/v1/donors/{donor.Id}/anonymize", $"\"{donor.Version}\""))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await LoginAsync(email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var users = await client.GetFromJsonAsync<List<UserResponse>>("/api/v1/users", Json, Ct);
        users!.Should().NotContain(u => u.Email == email || u.DisplayName == "Persona Ficticia");
    }

    [Fact]
    public async Task A_pickup_is_listed_confirmed_once_and_leaves_the_scheduled_list()
    {
        var tenant = await CreateTenantAsync();
        var donor = await CreateDonorAsync(tenant.Client, "Mercado Ficticio");
        var beans = await CreateBeansAsync(tenant.Client);
        await DonateAsync(tenant, donor.Id, beans.Id, 10m);
        var beneficiary = await CreatedAsync<BeneficiaryResponse>(PostAsync(tenant.Client, "/api/v1/beneficiaries",
            new CreateBeneficiaryRequest("Comedor Ficticio", BeneficiaryType.Organization, null)));
        var start = DateTimeOffset.UtcNow.AddDays(1);
        var slot = await CreatedAsync<PickupSlotResponse>(PostAsync(tenant.Client, "/api/v1/pickup-slots",
            new CreatePickupSlotRequest(start, start.AddHours(1), 5)));
        var distribution = await CreatedAsync<DistributionResponse>(PostAsync(tenant.Client, "/api/v1/distributions",
            new CreateDistributionRequest(beneficiary.Id, slot.Id, [new(beans.Id, 3m, null)])));

        var scheduled = await ListAsync(tenant.Client, "?status=Scheduled");
        scheduled.Items.Should().ContainSingle().Which.BeneficiaryName.Should().Be("Comedor Ficticio");
        scheduled.Items[0].Allocations.Should().ContainSingle().Which.Quantity.Should().Be(3m);

        for (var i = 0; i < 2; i++)
        {
            var response = await tenant.Client.PostAsync($"/api/v1/distributions/{distribution.Id}/pickup", null, Ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            (await ReadAsync<DistributionResponse>(response)).Status.Should().Be(DistributionStatus.PickedUp);
        }

        (await ListAsync(tenant.Client, "?status=Scheduled")).Items.Should().BeEmpty();

        var other = await CreateTenantAsync();
        (await ListAsync(other.Client, string.Empty)).TotalCount.Should().Be(0);
        (await other.Client.PostAsync($"/api/v1/distributions/{distribution.Id}/pickup", null, Ct))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_food_bank_endpoint_names_the_callers_food_bank()
    {
        var tenant = await CreateTenantAsync();

        var foodBank = await tenant.Client.GetFromJsonAsync<FoodBankResponse>("/api/v1/food-bank", Json, Ct);

        foodBank!.Id.Should().Be(tenant.FoodBankId);
        foodBank.Name.Should().StartWith("Banco ");
    }

    private static async Task<PagedResult<DistributionSummaryResponse>> ListAsync(HttpClient client, string query)
        => (await client.GetFromJsonAsync<PagedResult<DistributionSummaryResponse>>($"/api/v1/distributions{query}", Json, Ct))!;
}
