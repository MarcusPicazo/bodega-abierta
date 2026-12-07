using BodegaAbierta.Domain.Common;
using BodegaAbierta.Domain.Products;

namespace BodegaAbierta.Domain.Inventory;

/// <summary>
/// Converts between the quantities people type (kilograms with up to 3 decimals, or whole units) and the
/// integer "base units" stored in the ledger (ADR 0002): grams for <see cref="UnitOfMeasure.Kilogram"/>,
/// pieces for <see cref="UnitOfMeasure.Unit"/>. Integers make every sum exact, in C# and in SQL.
/// </summary>
public static class StockQuantity
{
    public const long GramsPerKilogram = 1000;

    public static long BaseUnitsPer(UnitOfMeasure unit) => unit switch
    {
        UnitOfMeasure.Kilogram => GramsPerKilogram,
        UnitOfMeasure.Unit => 1,
        _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, "Unknown unit of measure."),
    };

    /// <summary>
    /// 1.25 kg -&gt; 1250 g; 3 units -&gt; 3. Rejects quantities that do not fit a whole base unit
    /// (0.0005 kg, or half a can).
    /// </summary>
    public static long ToBaseUnits(decimal quantity, UnitOfMeasure unit)
    {
        var scaled = quantity * BaseUnitsPer(unit);
        if (scaled != decimal.Truncate(scaled))
        {
            throw unit == UnitOfMeasure.Unit
                ? new DomainRuleException("quantity.fractional_units", $"Products counted by unit need a whole number; {quantity} was given.")
                : new DomainRuleException("quantity.too_precise", $"{quantity} kg is more precise than one gram.");
        }

        return checked((long)scaled);
    }

    public static decimal FromBaseUnits(long baseUnits, UnitOfMeasure unit) => (decimal)baseUnits / BaseUnitsPer(unit);
}
