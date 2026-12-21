using BodegaAbierta.Application;
using BodegaAbierta.Application.Reports;
using BodegaAbierta.Domain.Inventory;
using BodegaAbierta.Domain.Products;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using static BodegaAbierta.Domain.Inventory.StockMovementType;
using static BodegaAbierta.Domain.Products.UnitOfMeasure;

namespace BodegaAbierta.UnitTests.Reports;

/// <summary>Phase 6: the impact formulas over the totals returned by the aggregate ledger query.</summary>
public sealed class ImpactCalculatorTests
{
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    private static ImpactReportResponse Calculate(ImpactReportOptions? options = null, params MovementTotal[] totals)
        => ImpactCalculator.Calculate(From, To, "America/Mexico_City", totals, options ?? new ImpactReportOptions());

    private static MovementTotal Total(UnitOfMeasure unit, StockMovementType type, long quantity) => new(unit, type, quantity);

    [Fact]
    public void Kilograms_come_from_grams_and_outflows_are_reported_as_positive_numbers()
    {
        var report = Calculate(null,
            Total(Kilogram, Intake, 120_500),
            Total(Kilogram, Allocation, -50_000),
            Total(Kilogram, Release, 5_000),
            Total(Kilogram, Waste, -6_025));

        report.KilogramsRescued.Should().Be(120.5m);
        report.KilogramsDistributed.Should().Be(45m);
        report.KilogramsWasted.Should().Be(6.025m);
        report.WastePercent.Should().Be(5m);
    }

    [Fact]
    public void Products_counted_by_unit_never_mix_into_kilograms()
    {
        var report = Calculate(null,
            Total(Kilogram, Intake, 10_000),
            Total(Unit, Intake, 48),
            Total(Unit, Allocation, -30),
            Total(Unit, Release, 6),
            Total(Unit, Waste, -2));

        report.KilogramsRescued.Should().Be(10m);
        report.UnitsRescued.Should().Be(48);
        report.UnitsDistributed.Should().Be(24);
        report.UnitsWasted.Should().Be(2);
        report.KilogramsDistributed.Should().Be(0m);
    }

    [Fact]
    public void Rations_are_distributed_kilograms_over_the_configured_factor_rounded_down()
    {
        var report = Calculate(new ImpactReportOptions { KilogramsPerRation = 0.4m }, Total(Kilogram, Allocation, -10_100));

        report.RationsEquivalent.Should().Be(25);
        report.Factors.KilogramsPerRation.Should().Be(0.4m);
    }

    [Fact]
    public void Co2e_counts_rescued_food_that_was_not_wasted_times_the_factor()
    {
        var report = Calculate(new ImpactReportOptions { Co2eKgPerKgFood = 2.5m },
            Total(Kilogram, Intake, 100_000),
            Total(Kilogram, Waste, -20_000));

        report.Co2eAvoidedKg.Should().Be(200m);
        report.Factors.Co2eKgPerKgFood.Should().Be(2.5m);
    }

    [Fact]
    public void Co2e_is_never_negative_when_more_is_wasted_than_rescued_in_the_period()
    {
        // Food received last month and thrown away this month.
        var report = Calculate(null, Total(Kilogram, Intake, 1_000), Total(Kilogram, Waste, -5_000));

        report.Co2eAvoidedKg.Should().Be(0m);
        report.WastePercent.Should().Be(500m);
    }

    [Fact]
    public void An_empty_period_has_zeros_and_no_waste_percent()
    {
        var report = Calculate();

        report.KilogramsRescued.Should().Be(0m);
        report.WastePercent.Should().BeNull();
        report.RationsEquivalent.Should().Be(0);
        report.Co2eAvoidedKg.Should().Be(0m);
        report.From.Should().Be(From);
        report.To.Should().Be(To);
        report.TimeZone.Should().Be("America/Mexico_City");
    }

    [Fact]
    public void Waste_percent_is_rounded_to_two_decimals()
    {
        var report = Calculate(null, Total(Kilogram, Intake, 3_000), Total(Kilogram, Waste, -1_000));

        report.WastePercent.Should().Be(33.33m);
    }

    [Fact]
    public void A_zero_ration_factor_is_rejected()
    {
        var act = () => Calculate(new ImpactReportOptions { KilogramsPerRation = 0 });

        act.Should().Throw<ArgumentException>();
    }

    [Fact(Skip = "TODO(Marcus): break the impact report down by product category")]
    public void Kilograms_are_also_broken_down_by_product_category()
    {
        // Arrange: totals for Grains and Dairy. Assert: ByCategory has one row per category and its
        // kilograms add up to the report totals.
    }

    [Fact]
    public void Period_bounds_are_local_midnights_in_mexico_city()
    {
        var (start, end) = ImpactReportService.ToInstants(From, To, "America/Mexico_City");

        start.Should().Be(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(-6)));
        end.Should().Be(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.FromHours(-6)));
        start.UtcDateTime.Should().Be(new DateTime(2026, 12, 1, 6, 0, 0, DateTimeKind.Utc));
    }
}

public sealed class ImpactReportQueryValidatorTests
{
    private static IValidator<ImpactReportQuery> CreateValidator()
        => new ServiceCollection().AddApplication().BuildServiceProvider().GetRequiredService<IValidator<ImpactReportQuery>>();

    [Fact]
    public void A_valid_period_passes()
        => CreateValidator().Validate(new ImpactReportQuery(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31))).IsValid.Should().BeTrue();

    [Fact]
    public void A_single_day_is_a_valid_period()
        => CreateValidator().Validate(new ImpactReportQuery(new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1))).IsValid.Should().BeTrue();

    [Fact]
    public void Both_dates_are_required()
    {
        var result = CreateValidator().Validate(new ImpactReportQuery());

        result.Errors.Select(e => e.PropertyName).Should().BeEquivalentTo(["from", "to"]);
    }

    [Fact]
    public void To_before_from_is_invalid()
    {
        var result = CreateValidator().Validate(new ImpactReportQuery(new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 31)));

        result.Errors.Should().ContainSingle().Which.PropertyName.Should().Be("to");
    }

    [Fact]
    public void A_period_longer_than_the_configured_maximum_is_invalid()
    {
        var result = CreateValidator().Validate(new ImpactReportQuery(new DateOnly(2024, 1, 1), new DateOnly(2026, 12, 31)));

        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Contain("731");
    }
}
