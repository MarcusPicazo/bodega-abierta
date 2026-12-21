using System.Net;
using System.Net.Http.Json;
using BodegaAbierta.Application.Reports;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;
using BodegaAbierta.IntegrationTests.Infrastructure;

namespace BodegaAbierta.IntegrationTests;

/// <summary>Phase 6: GET /api/v1/reports/impact, one aggregate query over the stock ledger.</summary>
public sealed class ImpactReportEndpointsTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    private const string Url = "/api/v1/reports/impact";

    private static readonly TimeSpan Cdmx = TimeSpan.FromHours(-6);

    /// <summary>
    /// December 2026 in one food bank: 100 kg of beans and 24 bottles of milk received, 40 kg and 10 bottles
    /// handed out, 2 kg given back, 5 kg and 1 bottle thrown away. Plus movements just outside the month.
    /// </summary>
    private async Task SeedLedgerAsync(TestTenant tenant)
    {
        await using var db = Sql.CreateDbContext(tenant.FoodBankId);

        var donor = new Donor(tenant.FoodBankId, "Central de Abasto (prueba)", DonorType.Business, null, null);
        var beans = new Product(tenant.FoodBankId, "Frijol negro", ProductCategory.Grains, UnitOfMeasure.Kilogram, isPerishable: false);
        var milk = new Product(tenant.FoodBankId, "Leche entera 1 L", ProductCategory.Dairy, UnitOfMeasure.Unit, isPerishable: false);

        var december = new DonationIntake(donor, "ana", new DateTimeOffset(2026, 12, 1, 0, 0, 0, Cdmx), null);
        var beansLot = december.AddLot(beans, tenant.StorageLocationId, 100m, null);
        var milkLot = december.AddLot(milk, tenant.StorageLocationId, 24m, null);

        // 30 November 23:59 local time: outside a report that starts on 1 December.
        var november = new DonationIntake(donor, "ana", new DateTimeOffset(2026, 11, 30, 23, 59, 0, Cdmx), null);
        var novemberLot = november.AddLot(beans, tenant.StorageLocationId, 7m, null);

        var mid = new DateTimeOffset(2026, 12, 15, 10, 0, 0, Cdmx);
        beansLot.RecordFromDevice(StockMovementType.Allocation, -40_000, "luis", mid, Guid.NewGuid(), null, null);
        beansLot.RecordFromDevice(StockMovementType.Release, 2_000, "luis", mid.AddHours(1), Guid.NewGuid(), null, null);
        beansLot.RecordFromDevice(StockMovementType.Waste, -5_000, "luis", mid.AddDays(1), Guid.NewGuid(), null, "Humedad");
        milkLot.RecordFromDevice(StockMovementType.Allocation, -10, "luis", mid, Guid.NewGuid(), null, null);
        milkLot.RecordFromDevice(StockMovementType.Waste, -1, "luis", mid, Guid.NewGuid(), null, "Envase roto");

        // An adjustment after a count is not rescued, distributed or wasted food.
        beansLot.RecordFromDevice(StockMovementType.Adjustment, -500, "luis", mid, Guid.NewGuid(), null, "Conteo");

        // 1 January 00:00 local time: outside a report that ends on 31 December.
        novemberLot.RecordFromDevice(StockMovementType.Waste, -7_000, "luis", new DateTimeOffset(2027, 1, 1, 0, 0, 0, Cdmx), Guid.NewGuid(), null, "Caducó");

        db.AddRange(donor, beans, milk, december, november);
        await db.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Report_sums_the_ledger_of_the_period_in_local_time()
    {
        var tenant = await CreateTenantAsync();
        await SeedLedgerAsync(tenant);

        var response = await tenant.Client.GetAsync($"{Url}?from=2026-12-01&to=2026-12-31", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var report = await ReadAsync<ImpactReportResponse>(response);
        report.KilogramsRescued.Should().Be(100m);
        report.KilogramsDistributed.Should().Be(38m);
        report.KilogramsWasted.Should().Be(5m);
        report.WastePercent.Should().Be(5m);
        report.UnitsRescued.Should().Be(24);
        report.UnitsDistributed.Should().Be(10);
        report.UnitsWasted.Should().Be(1);
        report.RationsEquivalent.Should().Be(76); // 38 kg / 0.5 kg per ration (default factor)
        report.Co2eAvoidedKg.Should().Be(237.5m); // (100 - 5) kg × 2.5 (default factor)
        report.Factors.Should().Be(new ImpactFactorsResponse(0.5m, 2.5m));
    }

    [Fact]
    public async Task Report_only_counts_the_current_food_bank()
    {
        var bankA = await CreateTenantAsync();
        var bankB = await CreateTenantAsync();
        await SeedLedgerAsync(bankB);

        var report = await bankA.Client.GetFromJsonAsync<ImpactReportResponse>($"{Url}?from=2026-01-01&to=2027-12-31", Json, Ct);

        report!.KilogramsRescued.Should().Be(0m);
        report.UnitsRescued.Should().Be(0);
        report.WastePercent.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("?from=2026-12-01")]
    [InlineData("?from=2026-12-31&to=2026-12-01")]
    [InlineData("?from=2020-01-01&to=2026-12-31")]
    public async Task Missing_or_invalid_periods_return_400(string queryString)
    {
        var tenant = await CreateTenantAsync();

        var response = await tenant.Client.GetAsync($"{Url}{queryString}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Report_without_a_food_bank_returns_400()
    {
        using var client = CreateClientWithoutFoodBank();

        var response = await client.GetAsync($"{Url}?from=2026-12-01&to=2026-12-31", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
