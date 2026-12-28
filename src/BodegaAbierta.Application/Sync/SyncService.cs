using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Common;
using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Inventory;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace BodegaAbierta.Application.Sync;

/// <summary>
/// Applies the movements a device recorded offline to the ledger (ADR 0002). Idempotent by
/// <c>ClientMovementId</c>, one result per movement, and never rejected for leaving a lot negative: the food
/// already left the warehouse, so it is stored and the lot shows up as a conflict.
/// </summary>
public sealed class SyncService(
    IBodegaDbContext db,
    ITenantContext tenant,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IValidator<SyncMovementsRequest> validator)
{
    /// <summary>Two devices syncing the same lot at once collide on its rowversion; reading it again solves it.</summary>
    private const int MaxAttempts = 5;

    /// <summary>Tolerance for phone clocks that run slightly ahead.</summary>
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    public async Task<SyncMovementsResponse> SyncMovementsAsync(SyncMovementsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        tenant.RequireFoodBankId();
        var actor = currentUser.RequireUserId();
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ApplyAsync(request.Movements, actor, cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                // A rowversion conflict, or the unique index on ClientMovementId because the same batch arrived
                // twice at the same time. Nothing was saved: start over from fresh rows.
                db.ClearTracking();
                if (attempt == MaxAttempts)
                {
                    throw new ConcurrencyConflictException("Another device is syncing the same lots. Please retry.", ex);
                }
            }
        }
    }

    private async Task<SyncMovementsResponse> ApplyAsync(
        IReadOnlyList<SyncMovementRequest> movements, string actor, CancellationToken cancellationToken)
    {
        var clientIds = movements.Select(m => m.ClientMovementId).Distinct().ToList();
        var known = (await db.StockMovements.AsNoTracking()
            .Where(m => clientIds.Contains(m.ClientMovementId))
            .Select(m => m.ClientMovementId)
            .ToListAsync(cancellationToken)).ToHashSet();

        var lotIds = movements.Select(m => m.InventoryLotId).Distinct().ToList();
        var lots = await db.InventoryLots
            .Where(l => lotIds.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id, cancellationToken);

        var beneficiaryIds = movements.Where(m => m.BeneficiaryId is not null).Select(m => m.BeneficiaryId!.Value).Distinct().ToList();
        var beneficiaries = (await db.Beneficiaries.AsNoTracking()
            .Where(b => beneficiaryIds.Contains(b.Id))
            .Select(b => b.Id)
            .ToListAsync(cancellationToken)).ToHashSet();

        var latest = timeProvider.GetUtcNow() + ClockSkew;
        var outcomes = new List<(SyncMovementRequest Movement, SyncOutcome Outcome, string? Code, string? Message)>();

        foreach (var movement in movements)
        {
            if (known.Contains(movement.ClientMovementId))
            {
                outcomes.Add((movement, SyncOutcome.Duplicate, null, null));
                continue;
            }

            try
            {
                Record(movement, lots, beneficiaries, latest, actor);
                known.Add(movement.ClientMovementId); // the same id twice in one batch
                outcomes.Add((movement, SyncOutcome.Applied, null, null));
            }
            catch (DomainRuleException ex)
            {
                outcomes.Add((movement, SyncOutcome.Rejected, ex.Code, ex.Message));
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        var results = outcomes
            .Select(o => new SyncMovementResult(
                o.Movement.ClientMovementId,
                o.Outcome,
                o.Code,
                o.Message,
                o.Movement.InventoryLotId,
                o.Outcome != SyncOutcome.Rejected && lots.TryGetValue(o.Movement.InventoryLotId, out var lot) ? lot.QuantityOnHand : null))
            .ToList();

        return new SyncMovementsResponse(results, lots.Values.Where(l => l.HasNegativeBalance).Select(l => l.Id).ToList());
    }

    private void Record(
        SyncMovementRequest movement,
        Dictionary<Guid, InventoryLot> lots,
        HashSet<Guid> beneficiaries,
        DateTimeOffset latest,
        string actor)
    {
        if (!lots.TryGetValue(movement.InventoryLotId, out var lot))
        {
            throw new DomainRuleException("sync.lot_not_found", $"Inventory lot '{movement.InventoryLotId}' was not found.");
        }

        if (movement.OccurredAt > latest)
        {
            throw new DomainRuleException("sync.in_future", "The movement's date is in the future; check the device's clock.");
        }

        if (movement.Reason?.Length > StockMovement.ReasonMaxLength)
        {
            throw new DomainRuleException("sync.reason_too_long", $"The reason can have at most {StockMovement.ReasonMaxLength} characters.");
        }

        var baseUnits = StockQuantity.ToBaseUnits(movement.Quantity, lot.Unit);
        var sourceId = (Guid?)null;

        switch (movement.Type)
        {
            case StockMovementType.Waste:
                RequireReason(movement);
                baseUnits = -RequirePositive(baseUnits);
                break;

            case StockMovementType.Allocation:
                baseUnits = -RequirePositive(baseUnits);
                sourceId = movement.BeneficiaryId is { } id && beneficiaries.Contains(id)
                    ? id
                    : throw new DomainRuleException("sync.beneficiary_not_found", "Say which beneficiary received the food.");
                break;

            case StockMovementType.Adjustment:
                RequireReason(movement);
                if (!currentUser.IsInRole(Roles.Coordinator))
                {
                    throw new DomainRuleException("sync.adjustment_needs_coordinator", "Only a Coordinator can record a physical count.");
                }

                break;

            default:
                throw new DomainRuleException("sync.type_not_allowed", $"{movement.Type} movements cannot be synced from a device.");
        }

        lot.RecordFromDevice(
            movement.Type, baseUnits, actor, movement.OccurredAt, movement.ClientMovementId, sourceId, movement.Reason);
    }

    private static long RequirePositive(long baseUnits)
        => baseUnits > 0
            ? baseUnits
            : throw new DomainRuleException("lot.quantity_not_positive", "The quantity must be greater than zero.");

    private static void RequireReason(SyncMovementRequest movement)
    {
        if (string.IsNullOrWhiteSpace(movement.Reason))
        {
            throw new DomainRuleException("movement.reason_required", $"A {movement.Type} movement needs a reason.");
        }
    }
}
