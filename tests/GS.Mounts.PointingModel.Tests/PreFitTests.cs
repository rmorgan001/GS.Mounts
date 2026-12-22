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

public sealed class PreFitTests
{
    private static readonly PointingFitSettings Settings = new() { LeaveOneOut = false };

    private static List<PointingMeasurement> Data(double[] truth) =>
        Synthetic.Spread(10).Select(p => Synthetic.Make(truth, p)).ToList();

    [Fact]
    public void Nothing_but_index_errors_leaves_nothing_before_the_fit()
    {
        PreFit.Rms(Data([200, -150, 0, 0, 0, 0])).ShouldNotBeNull().ShouldBe(0, 1e-6);
    }

    [Fact]
    public void Cone_and_polar_errors_are_left_when_only_the_index_is_taken_out()
    {
        var data = Data([200, -150, 120, -90, 400, -300]);

        var before = PreFit.Rms(data).ShouldNotBeNull();
        var after = PointingFitter.Fit(data, Settings).RmsArcsec;

        before.ShouldBeGreaterThan(100);
        after.ShouldBeLessThan(1, "the full fit explains exact data");
        before.ShouldBeGreaterThan(after * 50);
    }

    [Fact]
    public void The_pre_fit_is_never_better_than_the_full_fit()
    {
        var rng = new Random(2);
        var data = Synthetic.Spread(10).Select(p => Synthetic.Make([50, 20, 60, 30, 100, -80], p, 10, rng, 15)).ToList();

        var fit = PointingFitter.Fit(data, Settings);
        PreFit.Rms(data, fit.RobustWeights).ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(fit.WeightedRmsArcsec - 1e-9);
    }

    // Measured by the same weights, the baseline is never under the fit, though a down-weighted sync may make the plain figures say so.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Weighted_alike_the_pre_fit_stays_over_the_full_fit_with_a_bad_sync(int seed)
    {
        var rng = new Random(seed);
        var data = Synthetic.Spread(4).Select(p => Synthetic.Make([50, 20, 0, 0, 0, 0], p, 10, rng, 15)).ToList();
        data[2] = data[2] with { DeltaDeclination = data[2].DeltaDeclination + 300 / PointingModelEquations.ArcsecPerRadian };

        var fit = PointingFitter.Fit(data, Settings);

        fit.RobustWeights[2].ShouldBeLessThan(1);
        PreFit.Rms(data, fit.RobustWeights).ShouldNotBeNull().ShouldBeGreaterThanOrEqualTo(fit.WeightedRmsArcsec - 0.5);
    }

    [Fact]
    public void With_fewer_than_two_measurements_there_is_no_pre_fit()
    {
        PreFit.Rms([]).ShouldBeNull();
        PreFit.Rms(Data([1, 1, 1, 1, 1, 1]).Take(1).ToList()).ShouldBeNull();
    }
}
