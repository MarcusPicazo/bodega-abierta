using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;
using FluentValidation;

namespace BodegaAbierta.Application.Reports;

/// <summary><c>GET /api/v1/reports/impact?from=&amp;to=</c>: both dates are inclusive, local to the food bank.</summary>
public sealed record ImpactReportQuery(DateOnly? From = null, DateOnly? To = null);

/// <summary>
/// Conversion factors for the impact report. They are estimates, not measurements, so each food bank (or
/// deployment) can set its own in configuration (<c>ImpactReport:KilogramsPerRation</c>,
/// <c>ImpactReport:Co2eKgPerKgFood</c>). The values used are always echoed in the response.
/// </summary>
public sealed class ImpactReportOptions
{
    public const string SectionName = "ImpactReport";

    /// <summary>Kilograms of food that count as one ration (one meal for one person). Default 0.5 kg.</summary>
    public decimal KilogramsPerRation { get; set; } = 0.5m;

    /// <summary>Kilograms of CO₂-equivalent avoided per kilogram of food kept out of landfill. Default 2.5.</summary>
    public decimal Co2eKgPerKgFood { get; set; } = 2.5m;

    /// <summary>Longest period one report may cover, in days.</summary>
    public int MaxRangeDays { get; set; } = 731;
}

public sealed record ImpactFactorsResponse(decimal KilogramsPerRation, decimal Co2eKgPerKgFood);

/// <summary>
/// Impact of one food bank between two dates, computed from the stock ledger (ADR 0002).
/// Kilograms only count products measured in kilograms; products counted by unit (cans, bottles) are
/// reported apart in <c>Units*</c> because the catalog does not know how much one piece weighs.
/// </summary>
/// <param name="KilogramsRescued">Received from donors (Intake movements).</param>
/// <param name="KilogramsDistributed">Given to beneficiaries: allocations minus releases.</param>
/// <param name="KilogramsWasted">Thrown away (Waste movements).</param>
/// <param name="WastePercent">Wasted / rescued × 100, or null when nothing was rescued in the period.</param>
/// <param name="RationsEquivalent">Distributed kg / <c>KilogramsPerRation</c>, rounded down.</param>
/// <param name="Co2eAvoidedKg">(Rescued − wasted) kg × <c>Co2eKgPerKgFood</c>; an estimate, never negative.</param>
public sealed record ImpactReportResponse(
    DateOnly From,
    DateOnly To,
    string TimeZone,
    decimal KilogramsRescued,
    decimal KilogramsDistributed,
    decimal KilogramsWasted,
    decimal? WastePercent,
    long UnitsRescued,
    long UnitsDistributed,
    long UnitsWasted,
    long RationsEquivalent,
    decimal Co2eAvoidedKg,
    ImpactFactorsResponse Factors);

/// <summary>One row of the aggregate query: SUM(Quantity) in base units for one unit of measure and movement type.</summary>
public sealed record MovementTotal(UnitOfMeasure Unit, StockMovementType Type, long Quantity);

internal sealed class ImpactReportQueryValidator : AbstractValidator<ImpactReportQuery>
{
    public ImpactReportQueryValidator(Microsoft.Extensions.Options.IOptions<ImpactReportOptions> options)
    {
        var maxDays = options.Value.MaxRangeDays;

        RuleFor(q => q.From).NotNull().WithMessage("'from' is required (yyyy-MM-dd).");
        RuleFor(q => q.To).NotNull().WithMessage("'to' is required (yyyy-MM-dd).");
        RuleFor(q => q.To)
            .Must((q, to) => to >= q.From).WithMessage("'to' must be on or after 'from'.")
            .When(q => q.From is not null && q.To is not null);
        RuleFor(q => q.To)
            .Must((q, to) => to!.Value.DayNumber - q.From!.Value.DayNumber < maxDays)
            .WithMessage($"The period can cover at most {maxDays} days.")
            .When(q => q.From is not null && q.To is not null && q.To >= q.From);
    }
}
