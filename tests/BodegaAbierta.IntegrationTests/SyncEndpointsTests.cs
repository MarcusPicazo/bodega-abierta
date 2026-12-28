using System.Net;
using System.Net.Http.Json;
using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Beneficiaries;
using BodegaAbierta.Application.Donors;
using BodegaAbierta.Application.Intakes;
using BodegaAbierta.Application.Inventory;
using BodegaAbierta.Application.Products;
using BodegaAbierta.Application.Sync;
using BodegaAbierta.Domain.Beneficiaries;
using BodegaAbierta.Domain.Donors;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;
using BodegaAbierta.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.IntegrationTests;

/// <summary>Offline devices: idempotent uploads, no lost movements, conflicts flagged instead of rejected.</summary>
public sealed class SyncEndpointsTests(SqlServerFixture sql) : ApiTestBase(sql)
{
    private const string Url = "/api/v1/sync/movements";

    private sealed record World(TestTenant Tenant, Guid DonorId, Guid BeansId, Guid BeneficiaryId, Guid LotId);

    private static async Task<T> CreatedAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<T>(response);
    }

    /// <summary>A food bank with one lot of 10 kg of beans.</summary>
    private async Task<World> CreateWorldAsync()
    {
        var tenant = await CreateTenantAsync();
        var donor = await CreatedAsync<DonorResponse>(PostAsync(tenant.Client, "/api/v1/donors",
            new CreateDonorRequest("Supermercado La Esperanza", DonorType.Business, null, null)));
        var beans = await CreatedAsync<ProductResponse>(PostAsync(tenant.Client, "/api/v1/products",
            new CreateProductRequest("Frijol negro", ProductCategory.Grains, UnitOfMeasure.Kilogram, IsPerishable: false)));
        var beneficiary = await CreatedAsync<BeneficiaryResponse>(PostAsync(tenant.Client, "/api/v1/beneficiaries",
            new CreateBeneficiaryRequest("Comedor Ficticio", BeneficiaryType.Organization, null)));
        var intake = await CreatedAsync<DonationIntakeResponse>(PostAsync(tenant.Client, "/api/v1/donation-intakes",
            new CreateDonationIntakeRequest(donor.Id, "almacén", null, null, [new(beans.Id, tenant.StorageLocationId, 10m, null)])));
        return new World(tenant, donor.Id, beans.Id, beneficiary.Id, intake.Lots[0].Id);
    }

    private static SyncMovementRequest Delivery(World w, decimal kg, int minutesAgo = 5)
        => new(Guid.NewGuid(), w.LotId, StockMovementType.Allocation, kg, DateTimeOffset.UtcNow.AddMinutes(-minutesAgo), w.BeneficiaryId, null);

    private static SyncMovementRequest Waste(World w, decimal kg, string? reason = "Bolsa rota")
        => new(Guid.NewGuid(), w.LotId, StockMovementType.Waste, kg, DateTimeOffset.UtcNow.AddMinutes(-3), null, reason);

    private static async Task<SyncMovementsResponse> SyncAsync(HttpClient client, params SyncMovementRequest[] movements)
    {
        var response = await PostAsync(client, Url, new SyncMovementsRequest(movements));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await ReadAsync<SyncMovementsResponse>(response);
    }

    private static async Task<InventoryLotLedgerResponse> LedgerAsync(World w)
        => (await w.Tenant.Client.GetFromJsonAsync<InventoryLotLedgerResponse>($"/api/v1/inventory-lots/{w.LotId}/movements", Json, Ct))!;

    [Fact]
    public async Task Offline_movements_are_added_to_the_ledger()
    {
        var w = await CreateWorldAsync();

        var result = await SyncAsync(w.Tenant.Client, Delivery(w, 4m), Waste(w, 0.5m));

        result.Results.Should().OnlyContain(r => r.Outcome == SyncOutcome.Applied && r.QuantityOnHand == 5.5m);
        result.LotsInConflict.Should().BeEmpty();
        var ledger = await LedgerAsync(w);
        ledger.LedgerBalance.Should().Be(5.5m);
        ledger.IsConsistent.Should().BeTrue();
        ledger.Movements.Single(m => m.Type == StockMovementType.Allocation).SourceId.Should().Be(w.BeneficiaryId);
    }

    [Fact]
    public async Task Sending_the_same_batch_again_changes_nothing()
    {
        var w = await CreateWorldAsync();
        var movements = new[] { Delivery(w, 4m), Waste(w, 1m) };
        await SyncAsync(w.Tenant.Client, movements);

        var retry = await SyncAsync(w.Tenant.Client, movements);

        retry.Results.Should().OnlyContain(r => r.Outcome == SyncOutcome.Duplicate && r.QuantityOnHand == 5m);
        (await LedgerAsync(w)).Movements.Should().HaveCount(3);
    }

    [Fact]
    public async Task The_same_movement_twice_in_one_batch_counts_once()
    {
        var w = await CreateWorldAsync();
        var delivery = Delivery(w, 4m);

        var result = await SyncAsync(w.Tenant.Client, delivery, delivery);

        result.Results.Select(r => r.Outcome).Should().Equal(SyncOutcome.Applied, SyncOutcome.Duplicate);
        (await LedgerAsync(w)).LedgerBalance.Should().Be(6m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_devices_that_used_the_same_stock_are_both_kept_and_flagged_in_any_order(bool anaFirst)
    {
        var w = await CreateWorldAsync();
        using var ana = CreateClientAs(w.Tenant, "ana");
        using var luis = CreateClientAs(w.Tenant, "luis");
        var fromAna = Delivery(w, 6m, minutesAgo: 60);
        var fromLuis = Delivery(w, 7m, minutesAgo: 30);

        if (anaFirst)
        {
            await SyncAsync(ana, fromAna);
            await SyncAsync(luis, fromLuis);
        }
        else
        {
            await SyncAsync(luis, fromLuis);
            await SyncAsync(ana, fromAna);
        }

        var ledger = await LedgerAsync(w);
        ledger.LedgerBalance.Should().Be(-3m);
        ledger.IsConsistent.Should().BeTrue();
        var conflicts = await w.Tenant.Client.GetFromJsonAsync<List<InventoryLotResponse>>("/api/v1/inventory-lots/conflicts", Json, Ct);
        conflicts!.Should().ContainSingle().Which.Id.Should().Be(w.LotId);
    }

    [Fact]
    public async Task Devices_syncing_at_the_same_time_lose_nothing()
    {
        var w = await CreateWorldAsync();
        var batches = Enumerable.Range(0, 4).Select(_ => Delivery(w, 1m)).ToList();

        await Task.WhenAll(batches.Select(m => SyncAsync(w.Tenant.Client, m)));

        var ledger = await LedgerAsync(w);
        ledger.LedgerBalance.Should().Be(6m);
        ledger.IsConsistent.Should().BeTrue();
    }

    [Fact]
    public async Task A_bad_movement_is_rejected_with_a_code_and_does_not_block_the_rest()
    {
        var w = await CreateWorldAsync();

        var result = await SyncAsync(
            w.Tenant.Client,
            Waste(w, 1m, reason: null),
            Delivery(w, 1m) with { BeneficiaryId = Guid.NewGuid() },
            Delivery(w, 1m) with { InventoryLotId = Guid.NewGuid() },
            Delivery(w, -1m),
            Delivery(w, 1m) with { OccurredAt = DateTimeOffset.UtcNow.AddDays(1) },
            Delivery(w, 1m) with { Type = StockMovementType.Intake },
            Delivery(w, 2m));

        result.Results.Select(r => r.Code).Should().Equal(
            "movement.reason_required",
            "sync.beneficiary_not_found",
            "sync.lot_not_found",
            "lot.quantity_not_positive",
            "sync.in_future",
            "sync.type_not_allowed",
            null);
        (await LedgerAsync(w)).LedgerBalance.Should().Be(8m);
    }

    [Fact]
    public async Task Only_a_coordinator_can_resolve_a_conflict_with_a_physical_count()
    {
        var w = await CreateWorldAsync();
        await SyncAsync(w.Tenant.Client, Delivery(w, 12m));
        using var staff = CreateClientAs(w.Tenant, "ana", Roles.Warehouse);
        using var coordinator = CreateClientAs(w.Tenant, "coordinadora", Roles.Coordinator);
        var count = new SyncMovementRequest(
            Guid.NewGuid(), w.LotId, StockMovementType.Adjustment, 2m, DateTimeOffset.UtcNow, null, "Conteo físico: quedan 0 kg");

        (await SyncAsync(staff, count)).Results[0].Code.Should().Be("sync.adjustment_needs_coordinator");
        (await SyncAsync(coordinator, count)).LotsInConflict.Should().BeEmpty();

        (await LedgerAsync(w)).LedgerBalance.Should().Be(0m);
    }

    [Fact]
    public async Task A_device_cannot_touch_the_lots_of_another_food_bank()
    {
        var w = await CreateWorldAsync();
        var other = await CreateTenantAsync();

        var result = await SyncAsync(other.Client, Waste(w, 1m));

        result.Results[0].Code.Should().Be("sync.lot_not_found");
        (await LedgerAsync(w)).LedgerBalance.Should().Be(10m);
    }

    [Fact]
    public async Task Resending_an_intake_with_its_device_id_does_not_receive_the_food_twice()
    {
        var w = await CreateWorldAsync();
        var id = Guid.NewGuid();
        var request = new CreateDonationIntakeRequest(
            w.DonorId, "almacén", null, null, [new(w.BeansId, w.Tenant.StorageLocationId, 5m, null)], id);

        var first = await CreatedAsync<DonationIntakeResponse>(PostAsync(w.Tenant.Client, "/api/v1/donation-intakes", request));
        var retry = await CreatedAsync<DonationIntakeResponse>(PostAsync(w.Tenant.Client, "/api/v1/donation-intakes", request));

        first.Id.Should().Be(id);
        retry.Lots.Single().Id.Should().Be(first.Lots.Single().Id);
        await using var db = Sql.CreateDbContext(w.Tenant.FoodBankId);
        (await db.DonationIntakes.CountAsync(Ct)).Should().Be(2);
    }
}
