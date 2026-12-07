using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Beneficiaries;
using BodegaAbierta.Application.Distributions;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Application.Intakes;
using BodegaAbierta.Application.Inventory;
using BodegaAbierta.Application.Policies;
using BodegaAbierta.Application.Products;
using BodegaAbierta.Application.Rules;
using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.Policies;
using BodegaAbierta.Domain.Products;
using BodegaAbierta.IntegrationTests.Infrastructure;

namespace BodegaAbierta.IntegrationTests;

/// <summary>
/// Phase 5: tenant isolation through the HTTP API. Food bank A must not read, change or reference any row
/// of food bank B through any endpoint: by id it does not exist (404), in lists it never appears, and as a
/// reference inside a request it is "not found" (400). After every attempt B's data is unchanged.
/// (The SaveChanges write guard itself is TODO(Marcus): see TenantIsolationTests.)
/// </summary>
public sealed class TenantIsolationEndpointsTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    private sealed record Bank(
        TestTenant Tenant,
        HttpClient Staff,
        HttpClient Coordinator,
        DonorResponse Donor,
        ProductResponse Beans,
        BeneficiaryResponse Beneficiary,
        PickupSlotResponse Slot,
        DonationIntakeResponse Intake,
        DistributionResponse Distribution,
        PolicySetResponse ActivePolicy,
        PolicySetResponse DraftPolicy)
    {
        public Guid LotId => Intake.Lots.Single().Id;

        /// <summary>Every id this bank owns, to check that none of them leaks into the other bank's lists.</summary>
        public IEnumerable<Guid> AllIds =>
        [
            Tenant.FoodBankId, Tenant.StorageLocationId, Donor.Id, Beans.Id, Beneficiary.Id, Slot.Id, Intake.Id, LotId,
            Distribution.Id, ActivePolicy.Id, DraftPolicy.Id,
        ];
    }

    private static readonly JsonElement NoParameters = JsonDocument.Parse("{}").RootElement;

    private static async Task<T> CreatedAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<T>(response);
    }

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<T>(response);
    }

    /// <summary>A food bank with one row of every kind, created through the API like a real user would.</summary>
    private async Task<Bank> SeedBankAsync()
    {
        var tenant = await CreateTenantAsync();
        var staff = CreateClientAs(tenant, "ana");
        var coordinator = CreateClientAs(tenant, "coordinadora", Roles.Coordinator);

        var donor = await CreatedAsync<DonorResponse>(PostAsync(staff, "/api/v1/donors",
            new CreateDonorRequest("Supermercado La Esperanza", DonorType.Business, null, null)));
        var beans = await CreatedAsync<ProductResponse>(PostAsync(staff, "/api/v1/products",
            new CreateProductRequest("Frijol negro", ProductCategory.Grains, UnitOfMeasure.Kilogram, IsPerishable: false)));
        var beneficiary = await CreatedAsync<BeneficiaryResponse>(PostAsync(staff, "/api/v1/beneficiaries",
            new CreateBeneficiaryRequest("Familia López", BeneficiaryType.Household, null)));
        var startsAt = DateTimeOffset.UtcNow.AddDays(7);
        var slot = await CreatedAsync<PickupSlotResponse>(PostAsync(staff, "/api/v1/pickup-slots",
            new CreatePickupSlotRequest(startsAt, startsAt.AddHours(2), 5)));
        var intake = await CreatedAsync<DonationIntakeResponse>(PostAsync(staff, "/api/v1/donation-intakes",
            new CreateDonationIntakeRequest(donor.Id, "Ana (almacén)", null, null,
                [new DonationIntakeLineRequest(beans.Id, tenant.StorageLocationId, 20m, null)])));
        var distribution = await CreatedAsync<DistributionResponse>(PostAsync(staff, "/api/v1/distributions",
            new CreateDistributionRequest(beneficiary.Id, slot.Id, [new DistributionLineRequest(beans.Id, 5m, null)])));

        var toActivate = await CreatedAsync<PolicySetResponse>(PostAsync(staff, "/api/v1/policies",
            new CreatePolicySetRequest("Reglas vigentes", [new PolicyRuleRequest(RuleType.FefoAllocation, NoParameters)], null)));
        var submitted = await OkAsync<PolicySetResponse>(SendWithIfMatchAsync(
            staff, HttpMethod.Post, $"/api/v1/policies/{toActivate.Id}/submit", $"\"{toActivate.RowVersion}\""));
        var active = await OkAsync<PolicySetResponse>(SendWithIfMatchAsync(
            coordinator, HttpMethod.Post, $"/api/v1/policies/{submitted.Id}/approve", $"\"{submitted.RowVersion}\""));
        var draft = await CreatedAsync<PolicySetResponse>(PostAsync(staff, "/api/v1/policies",
            new CreatePolicySetRequest("Borrador", [new PolicyRuleRequest(RuleType.FefoAllocation, NoParameters)], null)));

        return new Bank(tenant, staff, coordinator, donor, beans, beneficiary, slot, intake, distribution, active, draft);
    }

    [Fact]
    public async Task Rows_of_another_food_bank_do_not_exist_when_fetched_by_id()
    {
        var b = await SeedBankAsync();
        var a = await SeedBankAsync();

        string[] urls =
        [
            $"/api/v1/donors/{b.Donor.Id}",
            $"/api/v1/products/{b.Beans.Id}",
            $"/api/v1/beneficiaries/{b.Beneficiary.Id}",
            $"/api/v1/pickup-slots/{b.Slot.Id}",
            $"/api/v1/donation-intakes/{b.Intake.Id}",
            $"/api/v1/inventory-lots/{b.LotId}",
            $"/api/v1/inventory-lots/{b.LotId}/movements",
            $"/api/v1/distributions/{b.Distribution.Id}",
            $"/api/v1/policies/{b.ActivePolicy.Id}",
            $"/api/v1/policies/{b.DraftPolicy.Id}",
        ];

        foreach (var url in urls)
        {
            var response = await a.Coordinator.GetAsync(new Uri(url, UriKind.Relative), Ct);
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"food bank A must not see {url} of food bank B");
        }
    }

    [Fact]
    public async Task Lists_never_contain_rows_of_another_food_bank()
    {
        var b = await SeedBankAsync();
        var a = await SeedBankAsync();

        string[] urls =
        [
            "/api/v1/donors",
            "/api/v1/products",
            "/api/v1/beneficiaries",
            "/api/v1/pickup-slots",
            "/api/v1/storage-locations",
            "/api/v1/inventory-lots",
            "/api/v1/inventory-lots/expiry-alerts",
            "/api/v1/policies",
            "/api/v1/audit-entries?pageSize=100",
        ];

        foreach (var url in urls)
        {
            var response = await a.Coordinator.GetAsync(new Uri(url, UriKind.Relative), Ct);
            response.StatusCode.Should().Be(HttpStatusCode.OK, url);

            var body = await response.Content.ReadAsStringAsync(Ct);
            foreach (var id in b.AllIds)
            {
                body.Should().NotContain(id.ToString(), $"{url} of food bank A leaked an id of food bank B");
            }
        }

        // Sanity check: the same lists do show A's own rows, so "not containing B" is meaningful.
        (await a.Coordinator.GetStringAsync(new Uri("/api/v1/donors", UriKind.Relative), Ct)).Should().Contain(a.Donor.Id.ToString());
    }

    [Fact]
    public async Task The_active_policy_of_another_food_bank_is_not_applied_or_shown()
    {
        var b = await SeedBankAsync();
        var a = await CreateTenantAsync(); // a food bank with no policy at all

        var response = await CreateClientAs(a, "ana").GetAsync(new Uri("/api/v1/policies/active", UriKind.Relative), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync(Ct)).Should().NotContain(b.ActivePolicy.Id.ToString());
    }

    [Fact]
    public async Task Rows_of_another_food_bank_cannot_be_changed_even_with_their_valid_etag()
    {
        var b = await SeedBankAsync();
        var a = await SeedBankAsync();
        var draftEtag = $"\"{b.DraftPolicy.RowVersion}\"";

        var attempts = new (string What, Task<HttpResponseMessage> Call)[]
        {
            ("PUT donor", SendWithIfMatchAsync(a.Staff, HttpMethod.Put, $"/api/v1/donors/{b.Donor.Id}", $"\"{b.Donor.Version}\"",
                new UpdateDonorRequest("Hackeado", DonorType.Business, null, null, IsActive: false))),
            ("PUT product", SendWithIfMatchAsync(a.Staff, HttpMethod.Put, $"/api/v1/products/{b.Beans.Id}", $"\"{b.Beans.Version}\"",
                new UpdateProductRequest("Hackeado", ProductCategory.Grains, UnitOfMeasure.Kilogram, IsPerishable: true))),
            ("PUT policy", SendWithIfMatchAsync(a.Staff, HttpMethod.Put, $"/api/v1/policies/{b.DraftPolicy.Id}", draftEtag,
                new UpdatePolicySetRequest("Hackeado", [new PolicyRuleRequest(RuleType.FefoAllocation, NoParameters)]))),
            ("submit policy", SendWithIfMatchAsync(a.Staff, HttpMethod.Post, $"/api/v1/policies/{b.DraftPolicy.Id}/submit", draftEtag)),
            ("approve policy", SendWithIfMatchAsync(a.Coordinator, HttpMethod.Post, $"/api/v1/policies/{b.DraftPolicy.Id}/approve", draftEtag)),
            ("reject policy", SendWithIfMatchAsync(a.Coordinator, HttpMethod.Post, $"/api/v1/policies/{b.DraftPolicy.Id}/reject", draftEtag,
                new RejectPolicySetRequest("Hackeado"))),
        };

        foreach (var (what, call) in attempts)
        {
            (await call).StatusCode.Should().Be(HttpStatusCode.NotFound, $"food bank A must not be able to {what} of food bank B");
        }

        var donor = await b.Staff.GetFromJsonAsync<DonorResponse>($"/api/v1/donors/{b.Donor.Id}", Json, Ct);
        donor.Should().BeEquivalentTo(b.Donor);
        var product = await b.Staff.GetFromJsonAsync<ProductResponse>($"/api/v1/products/{b.Beans.Id}", Json, Ct);
        product.Should().BeEquivalentTo(b.Beans);
        var draft = await b.Staff.GetFromJsonAsync<PolicySetResponse>($"/api/v1/policies/{b.DraftPolicy.Id}", Json, Ct);
        draft!.Status.Should().Be(PolicySetStatus.Draft);
        draft.Description.Should().Be("Borrador");
        draft.RowVersion.Should().Be(b.DraftPolicy.RowVersion);
    }

    [Fact]
    public async Task Rows_of_another_food_bank_cannot_be_used_as_references()
    {
        var b = await SeedBankAsync();
        var a = await SeedBankAsync();

        // A donation to A's warehouse, but from B's donor, of B's product, into B's shelf.
        var intake = await PostAsync(a.Staff, "/api/v1/donation-intakes", new CreateDonationIntakeRequest(
            b.Donor.Id, "Ana", null, null, [new DonationIntakeLineRequest(b.Beans.Id, b.Tenant.StorageLocationId, 5m, null)]));
        await ShouldBeNotFoundErrorsAsync(intake, "donorId", "lines[0].productId", "lines[0].storageLocationId");

        // A distribution for B's beneficiary, in B's slot, taking B's lot by hand.
        var distribution = await PostAsync(a.Staff, "/api/v1/distributions", new CreateDistributionRequest(
            b.Beneficiary.Id, b.Slot.Id, [new DistributionLineRequest(b.Beans.Id, 1m, b.LotId)]));
        await ShouldBeNotFoundErrorsAsync(distribution, "beneficiaryId", "pickupSlotId", "lines[0].productId", "lines[0].lotId");

        // The dry run must not leak B's stock either.
        var evaluation = await PostAsync(a.Staff, "/api/v1/policies/evaluate", new EvaluatePolicyRequest(
            EvaluationKind.Distribution, BeneficiaryId: b.Beneficiary.Id, PickupSlotId: b.Slot.Id,
            Lines: [new DistributionLineRequest(b.Beans.Id, 1m, null)]));
        evaluation.StatusCode.Should().Be(HttpStatusCode.BadRequest, await evaluation.Content.ReadAsStringAsync(Ct));

        // B's stock and slot are exactly as before.
        var lot = await b.Staff.GetFromJsonAsync<InventoryLotResponse>($"/api/v1/inventory-lots/{b.LotId}", Json, Ct);
        lot!.QuantityOnHand.Should().Be(15m);
        var ledger = await b.Staff.GetFromJsonAsync<InventoryLotLedgerResponse>($"/api/v1/inventory-lots/{b.LotId}/movements", Json, Ct);
        ledger!.Movements.Should().HaveCount(2);
        var slot = await b.Staff.GetFromJsonAsync<PickupSlotResponse>($"/api/v1/pickup-slots/{b.Slot.Id}", Json, Ct);
        slot!.ReservedCount.Should().Be(1);
    }

    [Fact]
    public async Task Requests_without_a_food_bank_fail_closed()
    {
        await SeedBankAsync();
        using var anonymous = Factory.CreateClient();

        var response = await anonymous.GetAsync(new Uri("/api/v1/donors", UriKind.Relative), Ct);

        ((int)response.StatusCode).Should().BeInRange(400, 499);
        (await response.Content.ReadAsStringAsync(Ct)).Should().NotContain("Supermercado La Esperanza");
    }

    private static async Task ShouldBeNotFoundErrorsAsync(HttpResponseMessage response, params string[] fields)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, text);

        using var body = JsonDocument.Parse(text);
        var errors = body.RootElement.GetProperty("errors");
        foreach (var field in fields)
        {
            errors.TryGetProperty(field, out _).Should().BeTrue($"'{field}' of food bank B must be reported as not found; got {text}");
        }
    }
}
