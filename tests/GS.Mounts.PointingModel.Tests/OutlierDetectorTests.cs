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
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

public sealed class OutlierDetectorTests
{
    private const double Arcsec = Math.PI / 180 / 3600;
    private static readonly double[] Truth = [200, -150, 120, -90, 400, -300];
    private static readonly PointingFitSettings Settings = new() { LeaveOneOut = false };

    private static List<PointingMeasurement> Good(int perSide = 10, double noise = 0, int seed = 5)
    {
        var rng = new Random(seed);
        return Synthetic.Spread(perSide).Select(p => Synthetic.Make(Truth, p, 10, noise > 0 ? rng : null, noise)).ToList();
    }

    // The same measurement with its declination error moved by this many arcseconds.
    private static PointingMeasurement Bad(PointingMeasurement m, double arcseconds) => m with { DeltaDeclination = m.DeltaDeclination + arcseconds * Arcsec };

    private static IReadOnlyList<OutlierFinding> Find(List<PointingMeasurement> data, bool[]? pinned = null) =>
        OutlierDetector.Find(data, pinned ?? new bool[data.Count], Settings);

    private static int[] Flagged(IReadOnlyList<OutlierFinding> findings) =>
        [.. Enumerable.Range(0, findings.Count).Where(i => findings[i].Kind != OutlierKind.None)];

    [Fact]
    public void Clean_data_has_no_suspects()
    {
        Flagged(Find(Good())).ShouldBeEmpty();
        Flagged(Find(Good(noise: 5))).ShouldBeEmpty();
    }

    [Fact]
    public void Three_twenty_arcminute_bad_syncs_among_twenty_good_ones_are_all_found_and_nothing_else()
    {
        var data = Good(10, noise: 5);
        data[3] = Bad(data[3], 1200);
        data[9] = Bad(data[9], -1200);
        data[15] = Bad(data[15], 1200);

        var findings = Find(data);

        Flagged(findings).ShouldBe([3, 9, 15]);
        findings[3].Kind.ShouldBe(OutlierKind.Gross);
        findings[3].ErrorDecArcsec.ShouldBe(1200, 150);
    }

    [Fact]
    public void Two_bad_syncs_as_the_first_two_do_not_hide_each_other()
    {
        var data = Good(10, noise: 5);
        data[0] = Bad(data[0], 1500);
        data[1] = Bad(data[1], -1500);

        Flagged(Find(data)).ShouldBe([0, 1]);
    }

    [Fact]
    public void A_moderate_miss_under_ten_arcminutes_is_an_outlier_not_a_gross_error()
    {
        var data = Good(10, noise: 5);
        data[7] = Bad(data[7], 200);

        var findings = Find(data);

        Flagged(findings).ShouldBe([7]);
        findings[7].Kind.ShouldBe(OutlierKind.Outlier);
    }

    [Fact]
    public void A_measurement_the_person_kept_is_never_flagged()
    {
        var data = Good(10, noise: 5);
        data[3] = Bad(data[3], 1200);
        var pinned = new bool[data.Count];
        pinned[3] = true;

        Flagged(Find(data, pinned)).ShouldBeEmpty();
    }

    [Fact]
    public void With_too_few_measurements_only_a_raw_error_of_five_degrees_is_gross()
    {
        var few = Good(2); // four
        few[1] = Bad(few[1], 1200);
        Flagged(Find(few)).ShouldBeEmpty();

        few[2] = Bad(few[2], 6 * 3600);
        Flagged(Find(few)).ShouldBe([2]);
    }

    [Fact]
    public void Between_six_and_eight_measurements_only_the_gross_rule_applies()
    {
        var seven = Good(10, noise: 5).Take(7).ToList();
        seven[2] = Bad(seven[2], 200);
        Flagged(Find(seven)).ShouldBeEmpty();

        seven[4] = Bad(seven[4], 2000);
        Flagged(Find(seven)).ShouldContain(4);
    }

    [Fact]
    public void Nothing_in_nothing_out()
    {
        Find([]).ShouldBeEmpty();
    }
}
