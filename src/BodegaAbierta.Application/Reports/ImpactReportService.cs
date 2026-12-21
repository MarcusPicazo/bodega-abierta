using BodegaAbierta.Application.Abstractions;
using BodegaAbierta.Application.Observability;
using BodegaAbierta.Application.Rules;
using BodegaAbierta.Domain.Inventory;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BodegaAbierta.Application.Reports;

/// <summary>
/// Phase 6 impact report. One aggregate query over the stock ledger; see docs/query-tuning.md for the plan.
/// </summary>
public sealed class ImpactReportService(
    IBodegaDbContext db,
    ITenantContext tenant,
    IValidator<ImpactReportQuery> validator,
    IOptions<ImpactReportOptions> options)
{
    public async Task<ImpactReportResponse> GetAsync(ImpactReportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        tenant.RequireFoodBankId();
        await validator.ValidateAndThrowAsync(query, cancellationToken);

        var from = query.From!.Value;
        var to = query.To!.Value;
        var zoneId = WeeklyWindow.DefaultTimeZoneId;
        var (start, endExclusive) = ToInstants(from, to, zoneId);

        using var activity = BodegaTelemetry.ActivitySource.StartActivity("ImpactReport");
        activity?.SetTag("bodega.report.days", to.DayNumber - from.DayNumber + 1);

        // A single GROUP BY over the ledger: at most 2 units × 4 types = 8 rows come back. The tenant query
        // filter adds FoodBankId = @tenant to both tables; the join only fetches the lot's unit of measure.
        var totals = await db.StockMovements.AsNoTracking()
            .Where(m => m.OccurredAt >= start && m.OccurredAt < endExclusive)
            .Where(m => m.Type == StockMovementType.Intake
                || m.Type == StockMovementType.Allocation
                || m.Type == StockMovementType.Release
                || m.Type == StockMovementType.Waste)
            .Join(db.InventoryLots.AsNoTracking(), m => m.InventoryLotId, l => l.Id, (m, l) => new { l.Unit, m.Type, m.Quantity })
            .GroupBy(x => new { x.Unit, x.Type })
            .Select(g => new MovementTotal(g.Key.Unit, g.Key.Type, g.Sum(x => x.Quantity)))
            .ToListAsync(cancellationToken);

        BodegaTelemetry.ImpactReports.Add(1);
        return ImpactCalculator.Calculate(from, to, zoneId, totals, options.Value);
    }

    /// <summary>[from 00:00, to + 1 day 00:00) in the food bank's local time, as instants.</summary>
    public static (DateTimeOffset Start, DateTimeOffset EndExclusive) ToInstants(DateOnly from, DateOnly to, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

        DateTimeOffset LocalMidnight(DateOnly date)
        {
            var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
            return new DateTimeOffset(local, zone.GetUtcOffset(local));
        }

        return (LocalMidnight(from), LocalMidnight(to.AddDays(1)));
    }
}
