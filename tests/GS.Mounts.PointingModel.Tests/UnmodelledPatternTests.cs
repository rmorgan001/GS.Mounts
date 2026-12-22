/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using GS.Mounts.PointingModel.Mathematics;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

public sealed class UnmodelledPatternTests
{
    private static PatternPoint At(double hours, double dec, double west, double north) => new(hours, dec, west, north);

    // Syncs spread over hour angle and declination, with the given leftovers as functions of where they are.
    private static List<PatternPoint> Spread(int n, Func<double, double, double> west, Func<double, double, double> north)
    {
        var rng = new Random(4);
        return [.. Enumerable.Range(0, n).Select(i =>
        {
            var hours = -5 + 10.0 * ((i * 7) % n) / (n - 1);
            var dec = -10 + 70.0 * ((i * 5) % n) / (n - 1);
            return At(hours, dec, west(hours, dec) + rng.NextDouble() * 4 - 2, north(hours, dec) + rng.NextDouble() * 4 - 2);
        })];
    }

    [Fact]
    public void A_leftover_that_grows_with_hour_angle_through_the_whole_night_is_a_pattern()
    {
        var found = UnmodelledPattern.Find(Spread(16, (h, _) => 8 * h, (_, _) => 0));

        found.ShouldNotBeNull();
        (found.Direction, found.Against).ShouldBe((PatternDirection.West, PatternAgainst.HourAngle));
        found.Correlation.ShouldBeGreaterThan(0.9);
    }

    [Fact]
    public void A_negative_trend_with_declination_is_found_with_its_sign()
    {
        var found = UnmodelledPattern.Find(Spread(16, (_, _) => 0, (_, d) => -1.5 * d))!;

        (found.Direction, found.Against).ShouldBe((PatternDirection.North, PatternAgainst.Declination));
        found.Correlation.ShouldBeLessThan(-0.9);
    }

    [Fact]
    public void Scatter_with_no_trend_is_not_a_pattern()
    {
        var rng = new Random(8);
        var data = Enumerable.Range(0, 30).Select(i => At(rng.NextDouble() * 10 - 5, rng.NextDouble() * 70 - 10, rng.NextDouble() * 20 - 10, rng.NextDouble() * 20 - 10)).ToList();

        UnmodelledPattern.Find(data).ShouldBeNull();
    }

    [Fact]
    public void Fewer_than_ten_syncs_are_too_few_to_say()
    {
        UnmodelledPattern.Find(Spread(9, (h, _) => 8 * h, (_, _) => 0)).ShouldBeNull();
        UnmodelledPattern.Find(Spread(10, (h, _) => 8 * h, (_, _) => 0)).ShouldNotBeNull();
    }

    [Fact]
    public void A_trend_that_only_the_first_syncs_show_is_not_stable_over_time()
    {
        var early = Spread(10, (h, _) => 8 * h, (_, _) => 0);
        var late = Spread(10, (_, _) => 0, (_, _) => 0).Select(p => p with { West = 0 }).ToList();

        UnmodelledPattern.Find([.. early.Concat(late)]).ShouldBeNull();
    }

    [Fact]
    public void A_trend_that_turns_the_other_way_half_way_through_is_not_stable_either()
    {
        var first = Spread(10, (h, _) => 8 * h, (_, _) => 0);
        var second = Spread(10, (h, _) => -8 * h, (_, _) => 0);

        UnmodelledPattern.Find([.. first.Concat(second)]).ShouldBeNull();
    }

    [Fact]
    public void A_trend_too_small_to_matter_is_not_a_pattern_however_well_it_correlates()
    {
        // Rounding errors of a tenth of an arcsecond that happen to line up.
        var tiny = Spread(16, (h, _) => 0.02 * h, (_, _) => 0).Select(p => p with { West = p.HourAngleHours * 0.02 }).ToList();

        UnmodelledPattern.Find(tiny).ShouldBeNull();
        UnmodelledPattern.Find(tiny, new PatternSettings { MinAmplitudeArcsec = 0.1 }).ShouldNotBeNull();
    }

    [Fact]
    public void The_thresholds_are_settings()
    {
        var data = Spread(16, (h, _) => 8 * h, (_, _) => 0);

        UnmodelledPattern.Find(data, new PatternSettings { MinCorrelation = 0.9999 }).ShouldBeNull();
        UnmodelledPattern.Find(data, new PatternSettings { MinMeasurements = 20 }).ShouldBeNull();
    }

    [Fact]
    public void Where_both_leftovers_trend_the_stronger_one_is_reported()
    {
        var data = Spread(16, (h, _) => 8 * h, (_, d) => 1.5 * d).Select((p, i) => i % 2 == 0 ? p with { West = p.West + 6 * (i % 5 - 2) } : p).ToList();

        var found = UnmodelledPattern.Find(data)!;

        Math.Abs(found.Correlation).ShouldBeGreaterThan(0.6);
    }
}
