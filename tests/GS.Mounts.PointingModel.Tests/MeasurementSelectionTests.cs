using GS.Mounts.PointingModel.Mathematics;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

/// <summary>Which measurements may enter a fit before outliers are looked for (spec sections 5.3, 7.3 and 9).</summary>
public sealed class MeasurementSelectionTests
{
    private const double Deg = Math.PI / 180;
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 22, 0, 0, TimeSpan.Zero);

    private static SelectionCandidate At(double hourAngle, double declination, double minutes = 0, double altitude = 50, bool flipped = false, bool pinned = false) =>
        new(hourAngle * Deg, declination * Deg, flipped, Start.AddMinutes(minutes), altitude, pinned);

    private static IReadOnlyList<SelectionKind> Judge(params SelectionCandidate[] candidates) =>
        MeasurementSelection.Judge(candidates, [.. candidates.Select(_ => true)], new SelectionSettings());

    [Fact]
    public void A_target_under_the_lowest_altitude_or_on_the_pole_is_left_out()
    {
        Judge(At(10, 20, altitude: 14.9), At(20, 20, altitude: 15), At(30, 89.7), At(40, 90.3), At(50, 89.4))
            .ShouldBe([SelectionKind.BelowAltitude, SelectionKind.Use, SelectionKind.NearPole, SelectionKind.NearPole, SelectionKind.Use]);
    }

    [Fact]
    public void A_newer_sync_close_in_place_and_time_replaces_the_older()
    {
        Judge(At(10, 20), At(10.5, 20, minutes: 9)).ShouldBe([SelectionKind.Duplicate, SelectionKind.Use]);
        Judge(At(10, 20), At(10.5, 20, minutes: 11)).ShouldBe([SelectionKind.Use, SelectionKind.Use]);
        Judge(At(10, 20), At(11.5, 20, minutes: 1)).ShouldBe([SelectionKind.Use, SelectionKind.Use]);
        Judge(At(10, 20), At(10, 20, minutes: 1, flipped: true)).ShouldBe([SelectionKind.Use, SelectionKind.Use]);
        Judge(At(10, 20, pinned: true), At(10, 20, minutes: 1)).ShouldBe([SelectionKind.Use, SelectionKind.Use]);
    }

    [Fact]
    public void A_sync_that_may_not_replace_another_leaves_it_in()
    {
        var both = new[] { At(10, 20), At(10, 20, minutes: 1) };

        MeasurementSelection.Judge(both, [true, false], new SelectionSettings()).ShouldBe([SelectionKind.Use, SelectionKind.Use]);
    }

    [Fact]
    public void Over_the_limit_the_oldest_go_but_the_ends_of_the_coverage_stay()
    {
        // The first four are the most easterly, most westerly, highest and lowest; the rest are inside them.
        var candidates = new List<SelectionCandidate> { At(-60, 20), At(60, 20), At(0, 70), At(0, -20) };
        candidates.AddRange(Enumerable.Range(0, 6).Select(i => At(-20 + 8 * i, 30, minutes: 20 * (i + 1))));

        var aged = MeasurementSelection.OverLimit(candidates, [.. Enumerable.Range(0, candidates.Count)], new SelectionSettings { PointLimit = 7 });

        aged.Order().ShouldBe([4, 5, 6]);
        MeasurementSelection.OverLimit(candidates, [0, 1, 2], new SelectionSettings { PointLimit = 7 }).ShouldBeEmpty();
    }

    [Fact]
    public void Low_targets_are_trusted_less()
    {
        MeasurementSelection.SigmaFactor(60).ShouldBe(1);
        MeasurementSelection.SigmaFactor(30).ShouldBe(1, 1e-9);
        MeasurementSelection.SigmaFactor(15).ShouldBe(1.93, 0.01);
    }
}
