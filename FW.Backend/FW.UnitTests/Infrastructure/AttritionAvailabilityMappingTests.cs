using FW.Application.Features.Attrition;
using FW.Infrastructure.Repositories;

namespace FW.UnitTests.Infrastructure;

public class AttritionAvailabilityMappingTests
{
    private static readonly DateOnly AsOf = new(2026, 11, 16);
    private static readonly DateOnly From = AsOf.AddDays(-70);

    private static List<AvailabilityRecord> History(int recentSlots = 1, int baselineSlots = 6) =>
        Enumerable.Range(0, 10)
            .Select(w => new AvailabilityRecord(From.AddDays(7 * w), w < 8 ? baselineSlots : recentSlots)).ToList();

    private static AttritionAssessment Assess(IReadOnlyList<AvailabilityRecord>? availability)
    {
        var shifts = Enumerable.Range(0, 10)
            .SelectMany(w => Enumerable.Range(0, 2)
                .Select(d => new ShiftRecord(From.AddDays(7 * w + d), true, false, 0, 0))).ToList();
        return AttritionScorer.Assess(new EmployeeActivity(1, "Employee", 1, shifts,
            Array.Empty<RequestRecord>(), availability), AsOf, new AttritionOptions());
    }

    [Fact]
    public void Complete_history_maps_in_week_order_and_drop_contributes_to_score()
    {
        var expected = History();
        var mapped = AttritionDataSource.MapAvailabilityWindow(expected.AsEnumerable().Reverse(), From, AsOf);

        Assert.Equal(expected, mapped);
        var result = Assess(mapped);
        var signal = Assert.Single(result.Signals, s => s.Key == "availability");
        Assert.Equal(6d, signal.Baseline);
        Assert.Equal(1d, signal.Recent);
        Assert.Equal(0.15, signal.Contribution);
        Assert.Equal(15, result.Score);
    }

    [Fact]
    public void Submitted_empty_recent_weeks_are_zero_slots_and_still_contribute()
    {
        var mapped = AttritionDataSource.MapAvailabilityWindow(History(recentSlots: 0), From, AsOf);

        Assert.NotNull(mapped);
        Assert.Equal(new[] { 0, 0 }, mapped.TakeLast(2).Select(r => r.Slots));
        var signal = Assert.Single(Assess(mapped).Signals, s => s.Key == "availability");
        Assert.Equal(0d, signal.Recent);
        Assert.Equal(1d, signal.SubScore);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    public void Missing_baseline_or_recent_submission_skips_signal_instead_of_assuming_zero(int missingWeek)
    {
        var records = History().Where((_, w) => w != missingWeek);
        var mapped = AttritionDataSource.MapAvailabilityWindow(records, From, AsOf);

        Assert.Null(mapped);
        var result = Assess(mapped);
        Assert.True(result.DataSufficient);
        Assert.Equal(6, result.Signals.Count);
        Assert.Equal(0, result.Score);
    }

    [Fact]
    public void No_submissions_returns_null_and_omits_signal()
    {
        var mapped = AttritionDataSource.MapAvailabilityWindow(Array.Empty<AvailabilityRecord>(), From, AsOf);

        Assert.Null(mapped);
        Assert.DoesNotContain(Assess(mapped).Signals, s => s.Key == "availability");
    }

    [Fact]
    public void Complete_history_with_no_registered_slots_preserves_scorer_opt_out()
    {
        var mapped = AttritionDataSource.MapAvailabilityWindow(History(0, 0), From, AsOf);

        Assert.NotNull(mapped);
        Assert.Equal(10, mapped.Count);
        Assert.DoesNotContain(Assess(mapped).Signals, s => s.Key == "availability");
    }

    [Fact]
    public void Window_uses_inclusive_start_and_exclusive_end()
    {
        var expected = History();
        var records = expected.Concat(new[]
        {
            new AvailabilityRecord(From.AddDays(-7), 100),
            new AvailabilityRecord(AsOf, 100)
        });

        Assert.Equal(expected, AttritionDataSource.MapAvailabilityWindow(records, From, AsOf));
    }

    [Fact]
    public void Window_length_follows_caller_instead_of_hardcoding_ten_weeks()
    {
        var records = History().TakeLast(3).ToList();

        Assert.Equal(records, AttritionDataSource.MapAvailabilityWindow(records, AsOf.AddDays(-21), AsOf));
    }
}
