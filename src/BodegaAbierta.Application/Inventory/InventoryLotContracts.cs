using BodegaAbierta.Application.Common;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;

namespace BodegaAbierta.Application.Inventory;

public sealed record ListInventoryLotsQuery(
    Guid? ProductId = null,
    LotStatus? Status = null,
    DateOnly? ExpiringOnOrBefore = null,
    int Page = 1,
    int PageSize = Paging.DefaultPageSize);

public sealed record InventoryLotResponse(
    Guid Id,
    Guid ProductId,
    Guid DonationIntakeId,
    Guid StorageLocationId,
    decimal InitialQuantity,
    decimal QuantityOnHand,
    UnitOfMeasure Unit,
    DateOnly? ExpiresOn,
    LotStatus Status,
    DateTimeOffset ReceivedAt,
    string Version);

public sealed record StockMovementResponse(
    Guid Id,
    StockMovementType Type,
    long QuantityBaseUnits,
    decimal Quantity,
    string Actor,
    DateTimeOffset OccurredAt,
    Guid ClientMovementId,
    Guid? SourceId,
    string? Reason);

/// <summary>
/// A lot's ledger. <see cref="LedgerBalance"/> is recomputed from the movements; it must equal the
/// cached <see cref="CachedQuantityOnHand"/> (<see cref="IsConsistent"/>), which the tests and a future
/// nightly check rely on.
/// </summary>
public sealed record InventoryLotLedgerResponse(
    Guid InventoryLotId,
    UnitOfMeasure Unit,
    decimal LedgerBalance,
    decimal CachedQuantityOnHand,
    bool IsConsistent,
    IReadOnlyList<StockMovementResponse> Movements);

internal static class InventoryLotMappings
{
    public static InventoryLotResponse ToResponse(this InventoryLot lot)
        => new(
            lot.Id,
            lot.ProductId,
            lot.DonationIntakeId,
            lot.StorageLocationId,
            lot.InitialQuantity,
            lot.QuantityOnHand,
            lot.Unit,
            lot.ExpiresOn,
            lot.Status,
            lot.ReceivedAt,
            VersionToken.Encode(lot.RowVersion));

    public static StockMovementResponse ToResponse(this StockMovement movement, UnitOfMeasure unit)
        => new(
            movement.Id,
            movement.Type,
            movement.Quantity,
            StockQuantity.FromBaseUnits(movement.Quantity, unit),
            movement.Actor,
            movement.OccurredAt,
            movement.ClientMovementId,
            movement.SourceId,
            movement.Reason);
}
