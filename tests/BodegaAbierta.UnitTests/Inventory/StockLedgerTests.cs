using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;
using static BodegaAbierta.UnitTests.Rules.TestData;

namespace BodegaAbierta.UnitTests.Inventory;

/// <summary>ADR 0002: the inventory is an append-only ledger and a lot's balance is the sum of its movements.</summary>
public sealed class StockLedgerTests
{
    private static readonly DateTimeOffset Later = ReceivedAt.AddHours(3);

    private static void ShouldViolate(Action act, string code)
        => act.Should().Throw<DomainRuleException>().Which.Code.Should().Be(code);

    private static void CacheShouldMatchLedger(InventoryLot lot)
        => StockQuantity.FromBaseUnits(StockLedger.Balance(lot.Movements), lot.Unit).Should().Be(lot.QuantityOnHand);

    [Fact]
    public void Receiving_a_lot_appends_an_opening_intake_movement_in_grams()
    {
        var lot = Lot(Product(), 12.5m, null);

        var intake = lot.Movements.Should().ContainSingle().Which;
        intake.Type.Should().Be(StockMovementType.Intake);
        intake.Quantity.Should().Be(12_500);
        intake.Actor.Should().Be("ana");
        intake.SourceId.Should().Be(lot.DonationIntakeId);
        intake.InventoryLotId.Should().Be(lot.Id);
        intake.FoodBankId.Should().Be(lot.FoodBankId);
        intake.ClientMovementId.Should().NotBeEmpty();
        lot.QuantityOnHand.Should().Be(12.5m);
        CacheShouldMatchLedger(lot);
    }

    [Fact]
    public void Products_counted_by_unit_are_stored_as_whole_pieces()
    {
        var lot = Lot(Product("Leche entera 1 L", UnitOfMeasure.Unit, perishable: true), 24, Nov(20));

        lot.Movements.Single().Quantity.Should().Be(24);
    }

    [Fact]
    public void A_fractional_number_of_units_violates_quantity_fractional_units()
        => ShouldViolate(() => Lot(Product("Atún en lata", UnitOfMeasure.Unit), 2.5m, null), "quantity.fractional_units");

    [Fact]
    public void Kilograms_more_precise_than_a_gram_violate_quantity_too_precise()
        => ShouldViolate(() => StockQuantity.ToBaseUnits(1.0005m, UnitOfMeasure.Kilogram), "quantity.too_precise");

    [Fact]
    public void Allocating_appends_a_negative_movement_linked_to_the_distribution()
    {
        var lot = Lot(Product(), 10, null);
        var distribution = new Distribution(Beneficiary(), Slot(), null, "luis", Later);

        distribution.Allocate(lot, 3.25m);

        var allocation = lot.Movements.Should().ContainSingle(m => m.Type == StockMovementType.Allocation).Which;
        allocation.Quantity.Should().Be(-3_250);
        allocation.SourceId.Should().Be(distribution.Id);
        allocation.Actor.Should().Be("luis");
        allocation.OccurredAt.Should().Be(Later);
        lot.QuantityOnHand.Should().Be(6.75m);
        CacheShouldMatchLedger(lot);
    }

    [Fact]
    public void The_balance_is_the_sum_of_the_movements()
    {
        var lot = Lot(Product(), 10, null);
        var first = new Distribution(Beneficiary("Familia A"), Slot(), null, "ana", Later);
        var second = new Distribution(Beneficiary("Familia B"), Slot(), null, "ana", Later);

        first.Allocate(lot, 4);
        second.Allocate(lot, 6);

        StockLedger.Balance(lot.Movements).Should().Be(0);
        lot.Movements.Select(m => m.Quantity).Should().Equal(10_000, -4_000, -6_000);
        lot.QuantityOnHand.Should().Be(0);
        lot.Status.Should().Be(LotStatus.Distributed);
    }

    [Fact]
    public void Two_offline_devices_on_the_same_lot_both_keep_their_movements_and_the_order_does_not_matter()
    {
        // Two operators, no signal, each hands out food from the same 10 kg lot: 6 kg and 7 kg.
        var tabletA = Guid.NewGuid();
        var tabletB = Guid.NewGuid();
        var syncAThenB = Lot(Product(), 10, null);
        var syncBThenA = Lot(Product(), 10, null);

        syncAThenB.RecordFromDevice(StockMovementType.Allocation, -6_000, "ana", Later, tabletA, null, null);
        syncAThenB.RecordFromDevice(StockMovementType.Allocation, -7_000, "luis", Later.AddMinutes(5), tabletB, null, null);

        syncBThenA.RecordFromDevice(StockMovementType.Allocation, -7_000, "luis", Later.AddMinutes(5), tabletB, null, null);
        syncBThenA.RecordFromDevice(StockMovementType.Allocation, -6_000, "ana", Later, tabletA, null, null);

        // Nothing is rejected or lost: appends commute, so both orders end at the same balance.
        syncAThenB.Movements.Should().HaveCount(3);
        syncBThenA.Movements.Should().HaveCount(3);
        syncAThenB.QuantityOnHand.Should().Be(-3).And.Be(syncBThenA.QuantityOnHand);
        StockLedger.Balance(syncAThenB.Movements).Should().Be(StockLedger.Balance(syncBThenA.Movements));

        // The goods really left, so the negative balance is flagged for a coordinator instead of failing.
        syncAThenB.HasNegativeBalance.Should().BeTrue();
        syncAThenB.Status.Should().Be(LotStatus.Distributed);
        syncAThenB.IsAllocatableOn(Nov(2)).Should().BeFalse();
        CacheShouldMatchLedger(syncAThenB);
    }

    [Fact]
    public void Resending_a_movement_with_the_same_client_id_does_not_duplicate_it()
    {
        var lot = Lot(Product(), 10, null);
        var clientMovementId = Guid.NewGuid();

        var first = lot.RecordFromDevice(StockMovementType.Allocation, -2_000, "ana", Later, clientMovementId, null, null);
        var retry = lot.RecordFromDevice(StockMovementType.Allocation, -2_000, "ana", Later, clientMovementId, null, null);

        retry.Should().BeSameAs(first);
        lot.Movements.Count(m => m.ClientMovementId == clientMovementId).Should().Be(1);
        lot.QuantityOnHand.Should().Be(8);
        CacheShouldMatchLedger(lot);
    }

    [Fact]
    public void A_positive_correction_makes_an_emptied_lot_available_again()
    {
        var lot = Lot(Product(), 5, null);
        new Distribution(Beneficiary(), Slot(), null, "ana", Later).Allocate(lot, 5);

        lot.RecordFromDevice(StockMovementType.Adjustment, 500, "coordinadora", Later.AddDays(1), Guid.NewGuid(), null, "Conteo físico");

        lot.QuantityOnHand.Should().Be(0.5m);
        lot.Status.Should().Be(LotStatus.Available);
        lot.Movements.Last().Reason.Should().Be("Conteo físico");
    }

    [Theory]
    [InlineData(StockMovementType.Intake, -1L)]
    [InlineData(StockMovementType.Release, -1L)]
    [InlineData(StockMovementType.Allocation, 1L)]
    [InlineData(StockMovementType.Waste, 1L)]
    [InlineData(StockMovementType.Adjustment, 0L)]
    [InlineData(StockMovementType.Transfer, 0L)]
    public void A_quantity_whose_sign_does_not_match_the_type_violates_movement_invalid_sign(StockMovementType type, long quantity)
    {
        var lot = Lot(Product(), 10, null);

        ShouldViolate(
            () => lot.RecordFromDevice(type, quantity, "ana", Later, Guid.NewGuid(), null, null),
            "movement.invalid_sign");
        lot.Movements.Should().ContainSingle();
    }

    [Fact]
    public void A_movement_needs_a_client_id()
    {
        var lot = Lot(Product(), 10, null);

        var act = () => lot.RecordFromDevice(StockMovementType.Waste, -1, "ana", Later, Guid.Empty, null, "roto");

        act.Should().Throw<ArgumentException>();
    }

    private const string WasteTodo = "TODO(Marcus): implement InventoryLot.RecordWaste";

    [Fact(Skip = WasteTodo)]
    public void RecordWaste_appends_a_negative_waste_movement_with_its_reason()
    {
    }

    [Fact(Skip = WasteTodo)]
    public void RecordWaste_of_the_whole_lot_marks_it_discarded()
    {
    }

    [Fact(Skip = WasteTodo)]
    public void RecordWaste_without_a_reason_violates_movement_reason_required()
    {
    }
}
