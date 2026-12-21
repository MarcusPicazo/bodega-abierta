using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;

namespace BodegaAbierta.Application.Reports;

/// <summary>
/// Turns the totals of the aggregate ledger query into the impact figures. Pure, so every formula is
/// unit tested without a database; the SQL only sums integers.
/// </summary>
public static class ImpactCalculator
{
    public static ImpactReportResponse Calculate(
        DateOnly from,
        DateOnly to,
        string timeZone,
        IEnumerable<MovementTotal> totals,
        ImpactReportOptions options)
    {
        ArgumentNullException.ThrowIfNull(totals);
        ArgumentNullException.ThrowIfNull(options);
        if (options.KilogramsPerRation <= 0)
        {
            throw new ArgumentException("KilogramsPerRation must be greater than zero.", nameof(options));
        }

        if (options.Co2eKgPerKgFood < 0)
        {
            throw new ArgumentException("Co2eKgPerKgFood cannot be negative.", nameof(options));
        }

        var rows = totals.ToList();

        long Sum(UnitOfMeasure unit, StockMovementType type)
            => rows.Where(r => r.Unit == unit && r.Type == type).Sum(r => r.Quantity);

        // Base units: grams for kilogram products, pieces for unit products. Outflows are negative in the ledger.
        long Rescued(UnitOfMeasure unit) => Sum(unit, StockMovementType.Intake);
        long Distributed(UnitOfMeasure unit) => -(Sum(unit, StockMovementType.Allocation) + Sum(unit, StockMovementType.Release));
        long Wasted(UnitOfMeasure unit) => -Sum(unit, StockMovementType.Waste);

        var rescuedKg = Kilograms(Rescued(UnitOfMeasure.Kilogram));
        var distributedKg = Kilograms(Distributed(UnitOfMeasure.Kilogram));
        var wastedKg = Kilograms(Wasted(UnitOfMeasure.Kilogram));

        decimal? wastePercent = rescuedKg > 0 ? Math.Round(wastedKg / rescuedKg * 100m, 2, MidpointRounding.AwayFromZero) : null;
        var rations = distributedKg > 0 ? (long)decimal.Floor(distributedKg / options.KilogramsPerRation) : 0;
        var co2e = Math.Round(Math.Max(0m, rescuedKg - wastedKg) * options.Co2eKgPerKgFood, 1, MidpointRounding.AwayFromZero);

        return new ImpactReportResponse(
            from,
            to,
            timeZone,
            rescuedKg,
            distributedKg,
            wastedKg,
            wastePercent,
            Rescued(UnitOfMeasure.Unit),
            Distributed(UnitOfMeasure.Unit),
            Wasted(UnitOfMeasure.Unit),
            rations,
            co2e,
            new ImpactFactorsResponse(options.KilogramsPerRation, options.Co2eKgPerKgFood));
    }

    // TODO(Marcus) [Phase 6]: food banks also report impact per product category (grains, dairy...). Add
    // `ProductCategory Category` to MovementTotal, group the query in ImpactReportService by it as well (it is
    // one more join, to Products; check the new plan as docs/query-tuning.md explains), and add
    // `IReadOnlyList<CategoryImpactResponse> ByCategory` (category, kg rescued, kg distributed, kg wasted) to the
    // response, built here. The totals above must not change. Remove the Skip from
    // ImpactCalculatorTests.Kilograms_are_also_broken_down_by_product_category and write its body.

    private static decimal Kilograms(long grams) => StockQuantity.FromBaseUnits(grams, UnitOfMeasure.Kilogram);
}
