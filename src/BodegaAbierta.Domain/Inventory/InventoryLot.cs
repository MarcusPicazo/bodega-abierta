using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Products;

namespace BodegaAbierta.Domain.Inventory;

public enum LotStatus
{
    Available = 0,
    Reserved = 1,
    Distributed = 2,
    Discarded = 3,
}

/// <summary>
/// A quantity of one product received together, with a single expiry date and location.
/// Created only through <see cref="DonationIntake.AddLot"/>.
/// </summary>
/// <remarks>
/// Stock lives in the append-only ledger (<see cref="StockMovement"/>, ADR 0002). Every change of
/// quantity goes through <see cref="Record"/>, which appends a movement and updates
/// <see cref="QuantityOnHand"/>, a cached copy of the ledger balance kept for fast FEFO queries.
/// </remarks>
public sealed class InventoryLot : VersionedEntity, ITenantOwned
{
    private readonly List<StockMovement> _movements = [];

    private InventoryLot() { } // EF Core

    internal InventoryLot(
        Guid foodBankId,
        Guid donationIntakeId,
        Product product,
        Guid storageLocationId,
        decimal quantity,
        DateOnly? expiresOn,
        DateTimeOffset receivedAt,
        string receivedBy)
    {
        FoodBankId = foodBankId;
        DonationIntakeId = donationIntakeId;
        ProductId = product.Id;
        Unit = product.Unit;
        StorageLocationId = storageLocationId;
        InitialQuantity = quantity;
        ExpiresOn = expiresOn;
        ReceivedAt = receivedAt;
        Status = LotStatus.Available;

        // The opening movement of every lot: the ledger starts at zero and the intake brings it up.
        Record(
            StockMovementType.Intake,
            StockQuantity.ToBaseUnits(quantity, Unit),
            receivedBy,
            receivedAt,
            Guid.CreateVersion7(),
            donationIntakeId,
            reason: null);
    }

    public Guid FoodBankId { get; private set; }

    public Guid DonationIntakeId { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid StorageLocationId { get; private set; }

    /// <summary>Copied from the product at receipt time so history is stable if the catalog changes.</summary>
    public UnitOfMeasure Unit { get; private set; }

    public decimal InitialQuantity { get; private set; }

    /// <summary>
    /// Cached ledger balance in the lot's <see cref="Unit"/> (kg or units), updated in the same
    /// transaction as every movement. The ledger is the source of truth; this column only makes reads fast.
    /// It can be negative after an offline sync (see <see cref="HasNegativeBalance"/>).
    /// </summary>
    public decimal QuantityOnHand { get; private set; }

    public DateOnly? ExpiresOn { get; private set; }

    public DateTimeOffset ReceivedAt { get; private set; }

    public LotStatus Status { get; private set; }

    /// <summary>
    /// Movements appended through this instance. When the lot is loaded from the database this holds
    /// only what was explicitly included; use <see cref="StockLedger.Balance"/> over a full query of the
    /// ledger to recompute a balance.
    /// </summary>
    public IReadOnlyCollection<StockMovement> Movements => _movements.AsReadOnly();

    /// <summary>
    /// More stock left the warehouse than the ledger says came in (two offline devices used the same
    /// stock). The movements are kept because the goods really left; a coordinator must reconcile.
    /// </summary>
    public bool HasNegativeBalance => QuantityOnHand < 0;

    /// <summary>Usable for an allocation on <paramref name="onDate"/>: available, with stock, not expired that day.</summary>
    public bool IsAllocatableOn(DateOnly onDate)
        => Status == LotStatus.Available && QuantityOnHand > 0 && (ExpiresOn is null || ExpiresOn >= onDate);

    /// <summary>
    /// Takes <paramref name="quantity"/> out of this lot for a distribution, as an
    /// <see cref="StockMovementType.Allocation"/> movement. Online path: overselling is rejected here.
    /// </summary>
    public StockMovement Allocate(decimal quantity, Guid distributionId, string actor, DateTimeOffset at)
    {
        if (quantity <= 0)
        {
            throw new DomainRuleException("lot.quantity_not_positive", "Allocated quantity must be greater than zero.");
        }

        if (Status != LotStatus.Available)
        {
            throw new DomainRuleException("lot.not_available", $"Lot {Id} is {Status} and cannot be allocated.");
        }

        if (quantity > QuantityOnHand)
        {
            throw new DomainRuleException(
                "lot.insufficient_quantity", $"Lot {Id} has {QuantityOnHand} on hand; {quantity} was requested.");
        }

        return Record(
            StockMovementType.Allocation,
            -StockQuantity.ToBaseUnits(quantity, Unit),
            actor,
            at,
            Guid.CreateVersion7(),
            distributionId,
            reason: null);
    }

    /// <summary>
    /// Appends a movement recorded by a device (possibly offline, synced later). Idempotent: a
    /// <paramref name="clientMovementId"/> already in <see cref="Movements"/> returns the existing row and
    /// changes nothing. Never rejected for leaving the balance negative: the goods already moved, so it
    /// is stored and <see cref="HasNegativeBalance"/> flags it for reconciliation.
    /// </summary>
    /// <remarks>
    /// The duplicate check only sees movements loaded into this instance, so the caller must load the
    /// lot's movements first. The unique index on (FoodBankId, ClientMovementId) is the last line of defense.
    /// </remarks>
    public StockMovement RecordFromDevice(
        StockMovementType type,
        long quantity,
        string actor,
        DateTimeOffset occurredAt,
        Guid clientMovementId,
        Guid? sourceId,
        string? reason)
    {
        var existing = _movements.FirstOrDefault(m => m.ClientMovementId == clientMovementId);
        if (existing is not null)
        {
            return existing;
        }

        return Record(type, quantity, actor, occurredAt, clientMovementId, sourceId, reason);
    }

    // TODO(Marcus) [Phase 4, ledger]: add `internal StockMovement Release(decimal quantity, Guid distributionId,
    // string actor, DateTimeOffset at)` for Distribution.Cancel. Rules: quantity > 0 (else "lot.quantity_not_positive");
    // the lot's balance after the release must not exceed InitialQuantity ("lot.release_exceeds_initial").
    // Do NOT touch QuantityOnHand or Status yourself: append the movement with
    // Record(StockMovementType.Release, +base units, ...) and let Record update the cache and the status.
    // Hint: StockQuantity.ToBaseUnits converts kg/units to the integer base units of the ledger.

    // TODO(Marcus): add `public void MoveTo(Guid storageLocationId)`. Rules: Guid.Empty -> ArgumentException;
    // only lots in status Available or Reserved can move (otherwise DomainRuleException with code
    // "lot.not_movable"); moving to the same location is a no-op. Moving the WHOLE lot changes no quantity, so it
    // appends no movement (the audit log records the location change). Fill in the skipped test stubs in
    // tests/BodegaAbierta.UnitTests/Inventory/InventoryLotTests.cs and remove their Skip. (Next step, later: a
    // POST /api/v1/inventory-lots/{id}/move endpoint that requires If-Match, like PUT /donors/{id}.)

    // TODO(Marcus) [ledger]: add `public StockMovement RecordWaste(decimal quantity, string actor, DateTimeOffset at,
    // string reason)` for food thrown away (expired, damaged). Rules: quantity > 0 and not above QuantityOnHand
    // ("lot.insufficient_quantity"), reason is required ("movement.reason_required"). Append a Waste movement
    // (negative) through Record; if the lot ends at zero, its status should be Discarded, not Distributed.
    // Write the unit tests in tests/BodegaAbierta.UnitTests/Inventory/StockLedgerTests.cs.

    /// <summary>
    /// The only place where quantity changes: append the movement, then refresh the cached balance and
    /// the status from it.
    /// </summary>
    private StockMovement Record(
        StockMovementType type,
        long quantity,
        string actor,
        DateTimeOffset occurredAt,
        Guid clientMovementId,
        Guid? sourceId,
        string? reason)
    {
        var movement = new StockMovement(this, type, quantity, actor, occurredAt, clientMovementId, sourceId, reason);
        _movements.Add(movement);

        QuantityOnHand += StockQuantity.FromBaseUnits(quantity, Unit);

        if (QuantityOnHand <= 0 && Status == LotStatus.Available)
        {
            Status = LotStatus.Distributed;
        }
        else if (QuantityOnHand > 0 && Status == LotStatus.Distributed)
        {
            Status = LotStatus.Available;
        }

        return movement;
    }
}
