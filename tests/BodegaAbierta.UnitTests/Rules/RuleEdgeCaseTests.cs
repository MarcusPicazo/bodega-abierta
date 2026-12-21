using BodegaAbierta.Application.Rules;
using BodegaAbierta.Application.Rules.Evaluators;
using BodegaAbierta.Domain.Distributions;
using BodegaAbierta.Domain.Products;
using NSubstitute;
using static BodegaAbierta.UnitTests.Rules.TestData;

namespace BodegaAbierta.UnitTests.Rules;

/// <summary>
/// Phase 5: edge cases per rule type (boundaries, ties, unusable lots, time zones, bad parameters).
/// The happy paths live in <see cref="RuleEvaluatorTests"/>. Pickup slots are on Tuesday 2026-11-10.
/// </summary>
public static class RuleEdgeCaseTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Product Milk() => Product("Leche", UnitOfMeasure.Unit, perishable: true);

    public sealed class FefoAllocation
    {
        private readonly FefoAllocationEvaluator _sut = new();

        [Fact]
        public async Task Picking_a_lot_without_expiry_while_an_expiring_lot_exists_is_an_error()
        {
            var beans = Product();
            var neverExpires = Lot(beans, 10, null);
            var expires = Lot(beans, 10, Nov(30));

            var violations = await _sut.EvaluateAsync("{}", Distribution(Slot(), ManualLine(0, beans, 2, neverExpires, neverExpires, expires)), Ct);

            violations.Should().ContainSingle(v => v.Code == "fefo.not_first_expiring");
        }

        [Fact]
        public async Task An_earlier_lot_that_is_already_expired_on_the_pickup_date_is_ignored()
        {
            var milk = Milk();
            var expiredByPickup = Lot(milk, 10, Nov(5));
            var chosen = Lot(milk, 10, Nov(20));

            var violations = await _sut.EvaluateAsync("{}", Distribution(Slot(), ManualLine(0, milk, 2, chosen, expiredByPickup, chosen)), Ct);

            violations.Should().BeEmpty();
        }

        [Fact]
        public async Task An_earlier_lot_that_is_already_empty_is_ignored()
        {
            var milk = Milk();
            var empty = Lot(milk, 4, Nov(12));
            new Distribution(Beneficiary(), Slot(), null, "ana", ReceivedAt).Allocate(empty, 4);
            var chosen = Lot(milk, 10, Nov(20));

            var violations = await _sut.EvaluateAsync("{}", Distribution(Slot(), ManualLine(0, milk, 2, chosen, empty, chosen)), Ct);

            violations.Should().BeEmpty();
        }

        [Fact]
        public async Task Lots_with_the_same_expiry_are_interchangeable()
        {
            var milk = Milk();
            var first = Lot(milk, 10, Nov(20));
            var second = Lot(milk, 10, Nov(20), ReceivedAt.AddDays(1));

            var violations = await _sut.EvaluateAsync("{}", Distribution(Slot(), ManualLine(0, milk, 2, second, first, second)), Ct);

            violations.Should().BeEmpty();
        }

        [Fact]
        public async Task Only_the_wrong_manual_line_is_reported_with_its_own_index()
        {
            var milk = Milk();
            var beans = Product();
            var slot = Slot();
            var sooner = Lot(milk, 10, Nov(12));
            var later = Lot(milk, 10, Nov(20));

            var violations = await _sut.EvaluateAsync("{}", Distribution(slot,
                FefoLine(0, beans, 1, slot, Lot(beans, 10, null)),
                ManualLine(1, milk, 2, later, sooner, later)), Ct);

            violations.Should().ContainSingle().Which.LineIndex.Should().Be(1);
        }

        [Fact]
        public void Empty_parameters_are_valid()
            => _sut.ValidateParameters("{}").Should().BeEmpty();

        [Theory]
        [InlineData(EvaluationKind.Distribution, true)]
        [InlineData(EvaluationKind.PickupSlot, false)]
        [InlineData(EvaluationKind.DonorDropOff, false)]
        public void Applies_only_to_distributions(EvaluationKind kind, bool applies)
            => _sut.AppliesTo(kind).Should().Be(applies);
    }

    public sealed class ExpiryAlert
    {
        private const string ThreeDays = """{"daysBeforeExpiry":3}""";
        private readonly ExpiryAlertEvaluator _sut = new();

        [Theory]
        [InlineData(13, true)]  // pickup + 3 days: inside the window
        [InlineData(14, false)] // pickup + 4 days: outside
        [InlineData(10, true)]  // expires on the pickup day itself
        public async Task Expiring_exactly_n_days_after_pickup_still_warns(int expiryDay, bool warns)
        {
            var milk = Milk();
            var slot = Slot();

            var violations = await _sut.EvaluateAsync(ThreeDays, Distribution(slot, FefoLine(0, milk, 1, slot, Lot(milk, 10, Nov(expiryDay)))), Ct);

            violations.Any(v => v.Code == "expiry.soon").Should().Be(warns);
        }

        [Fact]
        public async Task Lots_without_expiry_never_warn()
        {
            var beans = Product();
            var slot = Slot();

            var violations = await _sut.EvaluateAsync(ThreeDays, Distribution(slot, FefoLine(0, beans, 5, slot, Lot(beans, 10, null))), Ct);

            violations.Should().BeEmpty();
        }

        [Fact]
        public async Task Every_soon_expiring_pick_is_reported_on_its_own_line_and_only_as_a_warning()
        {
            var milk = Milk();
            var yogurt = Product("Yogur", UnitOfMeasure.Unit, perishable: true);
            var slot = Slot();

            var violations = await _sut.EvaluateAsync(ThreeDays, Distribution(slot,
                FefoLine(0, milk, 1, slot, Lot(milk, 10, Nov(11))),
                FefoLine(1, yogurt, 1, slot, Lot(yogurt, 10, Nov(12)))), Ct);

            violations.Select(v => v.LineIndex).Should().Equal(0, 1);
            violations.Should().OnlyContain(v => v.Severity == ViolationSeverity.Warning);
        }

        [Theory]
        [InlineData("""{"daysBeforeExpiry":1}""", true)]
        [InlineData("""{"daysBeforeExpiry":365}""", true)]
        [InlineData("""{"daysBeforeExpiry":366}""", false)]
        [InlineData("""{"daysBeforeExpiry":-1}""", false)]
        public void Days_must_be_between_1_and_365(string json, bool valid)
            => _sut.ValidateParameters(json).Should().HaveCount(valid ? 0 : 1);

        // TODO(Marcus) [Phase 5]: PickupSlot.PickupDate is DateOnly.FromDateTime(StartsAt.DateTime), i.e. the date in
        // whatever offset the client sent. A slot sent as UTC, Tuesday 20:00 in Mexico City = Wednesday 02:00Z, gets
        // Wednesday as its pickup date, so ExpiryAlert/FEFO look one day ahead. Write this test first (it should
        // fail), then fix PickupDate to use the food bank's local date (WeeklyWindow has a helper for "local today").
        [Fact(Skip = "TODO(Marcus): pickup date must be the local date even if the slot was sent in UTC")]
        public void A_slot_sent_in_utc_late_in_the_evening_keeps_its_local_pickup_date()
        {
        }

        [Fact]
        public void Does_not_apply_to_slots_or_donor_drop_offs()
        {
            _sut.AppliesTo(EvaluationKind.PickupSlot).Should().BeFalse();
            _sut.AppliesTo(EvaluationKind.DonorDropOff).Should().BeFalse();
        }
    }

    public sealed class PickupWindow
    {
        private const string TueThu9To14 = """{"days":["Tuesday","Thursday"],"open":"09:00","close":"14:00"}""";
        private readonly PickupWindowEvaluator _sut = new();

        private static DateTimeOffset Tuesday(int hour, int minute = 0) => new(2026, 11, 10, hour, minute, 0, Mexico);

        private Task<IReadOnlyList<RuleViolation>> EvaluateSlotAsync(string json, DateTimeOffset start, DateTimeOffset end, int capacity = 10)
            => _sut.EvaluateAsync(json, EvaluationContext.For(new PickupSlotProposal(start, end, capacity)), Ct);

        [Fact]
        public async Task A_slot_from_exactly_open_to_exactly_close_passes()
            => (await EvaluateSlotAsync(TueThu9To14, Tuesday(9), Tuesday(14))).Should().BeEmpty();

        [Theory]
        [InlineData(8, 30, 10, 0)]  // starts before opening
        [InlineData(13, 0, 14, 1)]  // ends one minute after closing
        public async Task A_slot_that_sticks_out_of_the_hours_is_an_error(int startHour, int startMinute, int endHour, int endMinute)
            => (await EvaluateSlotAsync(TueThu9To14, Tuesday(startHour, startMinute), Tuesday(endHour, endMinute)))
                .Should().ContainSingle(v => v.Code == "pickup.outside_window");

        [Fact]
        public async Task A_slot_that_crosses_midnight_is_an_error_even_if_both_days_are_open()
        {
            const string EveryDay = """{"days":["Monday","Tuesday","Wednesday","Thursday","Friday","Saturday","Sunday"],"open":"00:00","close":"23:59"}""";

            (await EvaluateSlotAsync(EveryDay, Tuesday(23), Tuesday(23).AddHours(2)))
                .Should().ContainSingle(v => v.Code == "pickup.outside_window");
        }

        [Fact]
        public async Task Times_sent_in_utc_are_checked_in_the_food_banks_local_time()
        {
            var tenAmInMexicoAsUtc = Tuesday(10).ToUniversalTime(); // 16:00Z

            (await EvaluateSlotAsync(TueThu9To14, tenAmInMexicoAsUtc, tenAmInMexicoAsUtc.AddHours(1))).Should().BeEmpty();
        }

        [Fact]
        public async Task The_window_uses_its_own_time_zone_when_one_is_given()
        {
            // 10:00 in Mexico City is 08:00 in Tijuana (UTC-8 in November): before the 09:00 opening there.
            const string Tijuana = """{"days":["Tuesday"],"open":"09:00","close":"14:00","timeZone":"America/Tijuana"}""";

            (await EvaluateSlotAsync(Tijuana, Tuesday(10), Tuesday(11))).Should().ContainSingle(v => v.Code == "pickup.outside_window");
        }

        [Fact]
        public async Task A_slot_can_break_both_rules_at_once()
        {
            const string WithMax = """{"days":["Tuesday"],"open":"09:00","close":"14:00","maxSlotCapacity":20}""";
            var wednesday = Tuesday(10).AddDays(1);

            var violations = await EvaluateSlotAsync(WithMax, wednesday, wednesday.AddHours(1), capacity: 21);

            violations.Select(v => v.Code).Should().BeEquivalentTo(["pickup.outside_window", "pickup.capacity_exceeds_max"]);
        }

        [Fact]
        public async Task Without_a_maximum_any_valid_capacity_is_accepted()
            => (await EvaluateSlotAsync(TueThu9To14, Tuesday(10), Tuesday(11), capacity: PickupSlot.MaxCapacity)).Should().BeEmpty();

        [Fact]
        public async Task A_distribution_is_checked_against_its_slot()
        {
            var wednesdaySlot = Slot(Tuesday(10).AddDays(1));

            (await _sut.EvaluateAsync(TueThu9To14, Distribution(wednesdaySlot), Ct)).Should().ContainSingle(v => v.Code == "pickup.outside_window");
        }

        [Theory]
        [InlineData("""{"days":[],"open":"09:00","close":"14:00"}""", "at least one day")]
        [InlineData("""{"days":["Tuesday","Tuesday"],"open":"09:00","close":"14:00"}""", "duplicates")]
        [InlineData("""{"days":["Tuesday"],"open":"9am","close":"14:00"}""", "'open'")]
        [InlineData("""{"days":["Tuesday"],"open":"14:00","close":"09:00"}""", "after 'open'")]
        [InlineData("""{"days":["Tuesday"],"open":"09:00","close":"14:00","timeZone":"Mars/Olympus"}""", "time zone")]
        [InlineData("""{"days":["Tuesday"],"open":"09:00","close":"14:00","maxSlotCapacity":0}""", "maxSlotCapacity")]
        [InlineData("""{"days":["Tuesday"],"open":"09:00","close":"14:00","maxSlotCapacity":501}""", "maxSlotCapacity")]
        [InlineData("""{"days":["Martes"],"open":"09:00","close":"14:00"}""", "$.days")]
        public void Invalid_parameters_are_reported(string json, string expectedFragment)
            => _sut.ValidateParameters(json).Should().ContainSingle().Which.Should().Contain(expectedFragment);

        [Fact]
        public void Applies_to_slots_and_distributions()
        {
            _sut.AppliesTo(EvaluationKind.PickupSlot).Should().BeTrue();
            _sut.AppliesTo(EvaluationKind.Distribution).Should().BeTrue();
        }
    }

    public sealed class BeneficiaryLimit
    {
        private const string TenKgPerWeek = """{"maxKg":10,"periodDays":7}""";
        private readonly IDistributionHistory _history = Substitute.For<IDistributionHistory>();

        private BeneficiaryLimitEvaluator Sut(decimal alreadyKg)
        {
            _history.GetKilogramsScheduledAsync(Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(alreadyKg);
            return new BeneficiaryLimitEvaluator(_history);
        }

        [Fact]
        public async Task Only_kilogram_lines_count_towards_the_limit()
        {
            var beans = Product();
            var milk = Milk();
            var slot = Slot();

            // 4 kg already + 6 kg of beans = 10 kg (at the limit); the 500 cartons of milk weigh nothing in the catalog.
            var violations = await Sut(alreadyKg: 4).EvaluateAsync(TenKgPerWeek, Distribution(slot,
                FefoLine(0, beans, 6, slot, Lot(beans, 50, null)),
                FefoLine(1, milk, 500, slot, Lot(milk, 500, Nov(20)))), Ct);

            violations.Should().BeEmpty();
        }

        [Fact]
        public async Task Several_kilogram_lines_are_added_together()
        {
            var beans = Product();
            var rice = Product("Arroz");
            var slot = Slot();

            var violations = await Sut(alreadyKg: 0).EvaluateAsync(TenKgPerWeek, Distribution(slot,
                FefoLine(0, beans, 6, slot, Lot(beans, 50, null)),
                FefoLine(1, rice, 4.001m, slot, Lot(rice, 50, null))), Ct);

            violations.Should().ContainSingle().Which.Should().Match<RuleViolation>(v =>
                v.Code == "beneficiary.limit_exceeded" && v.Severity == ViolationSeverity.Error && v.LineIndex == null);
        }

        [Fact]
        public async Task The_limit_is_checked_against_the_requested_quantity_even_if_stock_is_short()
        {
            var beans = Product();
            var slot = Slot();

            // 12 kg requested, only 3 kg in stock: the request itself is over the limit, so say so.
            var violations = await Sut(alreadyKg: 0).EvaluateAsync(TenKgPerWeek,
                Distribution(slot, FefoLine(0, beans, 12, slot, Lot(beans, 3, null))), Ct);

            violations.Should().ContainSingle(v => v.Code == "beneficiary.limit_exceeded");
        }

        [Theory]
        [InlineData("""{"maxKg":0,"periodDays":7}""", "maxKg")]
        [InlineData("""{"maxKg":-5,"periodDays":7}""", "maxKg")]
        [InlineData("""{"maxKg":10,"periodDays":0}""", "periodDays")]
        [InlineData("""{"maxKg":10,"periodDays":367}""", "periodDays")]
        [InlineData("""{"periodDays":7}""", "maxKg")]
        public void Invalid_parameters_are_reported(string json, string expectedFragment)
            => Sut(0).ValidateParameters(json).Should().ContainSingle().Which.Should().Contain(expectedFragment);

        [Fact]
        public void Applies_only_to_distributions()
        {
            var sut = Sut(0);
            sut.AppliesTo(EvaluationKind.Distribution).Should().BeTrue();
            sut.AppliesTo(EvaluationKind.PickupSlot).Should().BeFalse();
            sut.AppliesTo(EvaluationKind.DonorDropOff).Should().BeFalse();
        }
    }

    public sealed class DonorDropOffHours
    {
        private const string Weekdays8To12 = """{"days":["Monday","Tuesday","Wednesday","Thursday","Friday"],"open":"08:00","close":"12:00"}""";
        private readonly DonorDropOffHoursEvaluator _sut = new();

        private Task<IReadOnlyList<RuleViolation>> EvaluateAtAsync(DateTimeOffset at)
            => _sut.EvaluateAsync(Weekdays8To12, EvaluationContext.For(new DonorDropOffProposal(Guid.NewGuid(), at)), Ct);

        [Theory]
        [InlineData(8, 0, true)]   // exactly at opening
        [InlineData(12, 0, true)]  // exactly at closing
        [InlineData(7, 59, false)]
        [InlineData(12, 1, false)]
        public async Task Opening_and_closing_minutes_are_inclusive(int hour, int minute, bool allowed)
        {
            var violations = await EvaluateAtAsync(new DateTimeOffset(2026, 11, 10, hour, minute, 0, Mexico));

            violations.Should().HaveCount(allowed ? 0 : 1);
        }

        [Fact]
        public async Task Weekends_are_closed()
        {
            var saturdayTen = new DateTimeOffset(2026, 11, 14, 10, 0, 0, Mexico);

            (await EvaluateAtAsync(saturdayTen)).Should().ContainSingle(v => v.Code == "donor.outside_dropoff_hours");
        }

        [Fact]
        public async Task The_message_tells_the_donor_when_to_come()
        {
            var violation = (await EvaluateAtAsync(new DateTimeOffset(2026, 11, 10, 18, 0, 0, Mexico))).Single();

            violation.Message.Should().Contain("08:00-12:00").And.Contain("Monday");
        }

        [Fact]
        public void Invalid_parameters_are_reported()
            => _sut.ValidateParameters("""{"days":["Monday"],"open":"12:00","close":"08:00"}""").Should().ContainSingle();

        [Fact]
        public void Applies_only_to_donor_drop_offs()
        {
            _sut.AppliesTo(EvaluationKind.DonorDropOff).Should().BeTrue();
            _sut.AppliesTo(EvaluationKind.Distribution).Should().BeFalse();
            _sut.AppliesTo(EvaluationKind.PickupSlot).Should().BeFalse();
        }
    }
}
