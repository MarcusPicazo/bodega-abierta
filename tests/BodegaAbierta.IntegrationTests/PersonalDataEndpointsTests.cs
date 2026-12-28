using System.Net;
using System.Net.Http.Json;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Beneficiaries;
using BodegaAbierta.Application.Distributions;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Application.Intakes;
using BodegaAbierta.Application.Privacy;
using BodegaAbierta.Application.Products;
using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.Products;
using BodegaAbierta.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.IntegrationTests;

/// <summary>ARCO rights (LFPDPPP): export and anonymize one person's data. All people here are fictional.</summary>
public sealed class PersonalDataEndpointsTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    private const string PersonName = "Persona Ficticia Uno";
    private const string PersonEmail = "persona.uno@example.org";
    private const string PersonPhone = "555-0100";
    private const string PersonNote = "Entregó la hermana de Persona Uno";

    private static async Task<T> CreatedAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<T>(response);
    }

    private static Task<DonorResponse> CreateDonorAsync(TestTenant tenant)
        => CreatedAsync<DonorResponse>(PostAsync(tenant.Client, "/api/v1/donors",
            new CreateDonorRequest(PersonName, DonorType.Individual, PersonEmail, PersonPhone)));

    private static async Task<DonationIntakeResponse> DonateAsync(TestTenant tenant, Guid donorId)
    {
        var beans = await CreatedAsync<ProductResponse>(PostAsync(tenant.Client, "/api/v1/products",
            new CreateProductRequest("Frijol negro", ProductCategory.Grains, UnitOfMeasure.Kilogram, IsPerishable: false)));
        return await CreatedAsync<DonationIntakeResponse>(PostAsync(tenant.Client, "/api/v1/donation-intakes",
            new CreateDonationIntakeRequest(donorId, "almacén", null, PersonNote, [new(beans.Id, tenant.StorageLocationId, 10m, null)])));
    }

    private static string ETag(string version) => $"\"{version}\"";

    [Fact]
    public async Task Exporting_a_donor_returns_their_data_and_donations()
    {
        var tenant = await CreateTenantAsync();
        var donor = await CreateDonorAsync(tenant);
        var intake = await DonateAsync(tenant, donor.Id);

        var export = await tenant.Client.GetFromJsonAsync<DonorPersonalDataResponse>(
            $"/api/v1/donors/{donor.Id}/personal-data", Json, Ct);

        export!.Name.Should().Be(PersonName);
        export.Email.Should().Be(PersonEmail);
        export.Phone.Should().Be(PersonPhone);
        var donation = export.Donations.Should().ContainSingle().Which;
        donation.DonationIntakeId.Should().Be(intake.Id);
        donation.Notes.Should().Be(PersonNote);
    }

    [Fact]
    public async Task Anonymizing_a_donor_removes_the_person_everywhere_and_keeps_the_stock()
    {
        var tenant = await CreateTenantAsync();
        var donor = await CreateDonorAsync(tenant);
        var intake = await DonateAsync(tenant, donor.Id);

        var response = await SendWithIfMatchAsync(
            tenant.Client, HttpMethod.Post, $"/api/v1/donors/{donor.Id}/anonymize", ETag(donor.Version));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var anonymized = await ReadAsync<DonorResponse>(response);
        anonymized.Name.Should().Be(Donor.AnonymizedName);
        anonymized.IsActive.Should().BeFalse();

        await using var db = Sql.CreateDbContext(tenant.FoodBankId);
        var storedIntake = await db.DonationIntakes.Include(i => i.Lots).SingleAsync(i => i.Id == intake.Id, Ct);
        storedIntake.Notes.Should().BeNull();
        storedIntake.Lots.Single().QuantityOnHand.Should().Be(10m);

        // The audit log still says that something happened, by whom and when, but no longer to whom.
        var audits = await db.AuditEntries.ToListAsync(Ct);
        audits.Where(a => a.EntityId == donor.Id.ToString()).Should().HaveCount(2);
        var snapshots = string.Concat(audits.Select(a => a.BeforeJson + a.AfterJson));
        snapshots.Should().NotContain(PersonName).And.NotContain(PersonEmail).And.NotContain(PersonPhone)
            .And.NotContain("hermana");
    }

    [Fact]
    public async Task Anonymizing_with_a_stale_version_is_412_and_changes_nothing()
    {
        var tenant = await CreateTenantAsync();
        var donor = await CreateDonorAsync(tenant);
        var update = await SendWithIfMatchAsync(tenant.Client, HttpMethod.Put, $"/api/v1/donors/{donor.Id}", ETag(donor.Version),
            new UpdateDonorRequest(PersonName, DonorType.Individual, PersonEmail, "555-0199", true));
        update.StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await SendWithIfMatchAsync(
            tenant.Client, HttpMethod.Post, $"/api/v1/donors/{donor.Id}/anonymize", ETag(donor.Version));

        response.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        var current = await tenant.Client.GetFromJsonAsync<DonorResponse>($"/api/v1/donors/{donor.Id}", Json, Ct);
        current!.Name.Should().Be(PersonName);
    }

    [Fact]
    public async Task Another_food_bank_cannot_export_or_anonymize_the_donor()
    {
        var owner = await CreateTenantAsync();
        var other = await CreateTenantAsync();
        var donor = await CreateDonorAsync(owner);

        (await other.Client.GetAsync($"/api/v1/donors/{donor.Id}/personal-data", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await SendWithIfMatchAsync(other.Client, HttpMethod.Post, $"/api/v1/donors/{donor.Id}/anonymize", ETag(donor.Version)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        var current = await owner.Client.GetFromJsonAsync<DonorResponse>($"/api/v1/donors/{donor.Id}", Json, Ct);
        current!.Name.Should().Be(PersonName);
    }

    [Fact]
    public async Task Warehouse_staff_cannot_use_the_arco_endpoints()
    {
        var tenant = await CreateTenantAsync();
        var donor = await CreateDonorAsync(tenant);
        using var staff = CreateClientAs(tenant, "ana", Roles.Warehouse);

        (await staff.GetAsync($"/api/v1/donors/{donor.Id}/personal-data", Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_beneficiary_can_be_exported_and_anonymized()
    {
        var tenant = await CreateTenantAsync();
        var beneficiary = await CreatedAsync<BeneficiaryResponse>(PostAsync(tenant.Client, "/api/v1/beneficiaries",
            new CreateBeneficiaryRequest("Familia Ficticia", BeneficiaryType.Household, PersonPhone)));

        var export = await tenant.Client.GetFromJsonAsync<BeneficiaryPersonalDataResponse>(
            $"/api/v1/beneficiaries/{beneficiary.Id}/personal-data", Json, Ct);
        export!.Name.Should().Be("Familia Ficticia");
        export.Distributions.Should().BeEmpty();

        var response = await SendWithIfMatchAsync(
            tenant.Client, HttpMethod.Post, $"/api/v1/beneficiaries/{beneficiary.Id}/anonymize", ETag(beneficiary.Version));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        await using var db = Sql.CreateDbContext(tenant.FoodBankId);
        (await db.Beneficiaries.SingleAsync(b => b.Id == beneficiary.Id, Ct)).Phone.Should().BeNull();
        var snapshots = string.Concat((await db.AuditEntries.ToListAsync(Ct)).Select(a => a.BeforeJson + a.AfterJson));
        snapshots.Should().NotContain("Familia Ficticia").And.NotContain(PersonPhone);
    }

    [Fact]
    public async Task A_beneficiary_with_a_scheduled_pickup_cannot_be_anonymized_yet()
    {
        var tenant = await CreateTenantAsync();
        var donor = await CreateDonorAsync(tenant);
        var intake = await DonateAsync(tenant, donor.Id);
        var beneficiary = await CreatedAsync<BeneficiaryResponse>(PostAsync(tenant.Client, "/api/v1/beneficiaries",
            new CreateBeneficiaryRequest("Familia Ficticia", BeneficiaryType.Household, null)));
        var start = DateTimeOffset.UtcNow.AddDays(2);
        var slot = await CreatedAsync<PickupSlotResponse>(PostAsync(tenant.Client, "/api/v1/pickup-slots",
            new CreatePickupSlotRequest(start, start.AddHours(1), 5)));
        await CreatedAsync<DistributionResponse>(PostAsync(tenant.Client, "/api/v1/distributions",
            new CreateDistributionRequest(beneficiary.Id, slot.Id, [new(intake.Lots[0].ProductId, 2m, null)])));

        var response = await SendWithIfMatchAsync(
            tenant.Client, HttpMethod.Post, $"/api/v1/beneficiaries/{beneficiary.Id}/anonymize", ETag(beneficiary.Version));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("privacy.pending_distribution");
    }
}
