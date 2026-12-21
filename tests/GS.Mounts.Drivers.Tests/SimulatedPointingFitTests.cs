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
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>The pointing model's fitter against the simulator's exact geometry (spec sections 5.3 and 15): the equations are first order, the simulator is not.</summary>
public sealed class SimulatedPointingFitTests
{
    private const double Arcsec = Math.PI / 180 / 3600;
    private const double Deg = Math.PI / 180;
    private static readonly double Latitude = 45 * Deg;

    private static readonly PointingFitSettings Wide = new()
    {
        PriorCh = new(0, 1e9),
        PriorNp = new(0, 1e9),
        SystematicFloorArcsec = 1,
        LeaveOneOut = false,
    };

    // Twenty positions on both pier sides, hour angle -5 to +5 h, declination from -30 up to the limit given.
    private static List<(double H, double Dec, bool Flipped)> Positions(double maxDecDegrees)
    {
        var list = new List<(double, double, bool)>();
        for (var side = 0; side < 2; side++)
            for (var i = 0; i < 10; i++)
            {
                var hours = -5 + 10.0 * i / 9;
                var dec = -30 + (maxDecDegrees + 30) * ((i * 7 + side * 3) % 10) / 9;
                list.Add((hours * Math.PI / 12, dec * Deg, side == 1));
            }

        return list;
    }

    private static SimulatedPointingErrors Errors(double ih, double id, double ch, double np, double ma, double me) => new()
    {
        IndexHourAngleArcseconds = ih,
        IndexDeclinationArcseconds = id,
        ConeArcseconds = ch,
        NonPerpendicularArcseconds = np,
        PolarAzimuthArcseconds = ma,
        PolarElevationArcseconds = me,
    };

    private static List<PointingMeasurement> Measurements(SimulatedPointingErrors e, IEnumerable<(double H, double Dec, bool Flipped)> positions) =>
        positions.Select(p =>
        {
            var m = SimulatedPointing.Measure(e, Latitude, p.H, p.Dec, p.Flipped);
            return new PointingMeasurement(m.HourAngle, m.Declination, m.DeltaHourAngle, m.DeltaDeclination, 10);
        }).ToList();

    [Fact]
    public void With_every_term_up_to_two_arcminutes_and_declination_to_seventy_each_term_is_recovered_within_a_second_of_arc()
    {
        double[] truth = [120, -90, 110, -80, 130, -100];
        var e = Errors(truth[0], truth[1], truth[2], truth[3], truth[4], truth[5]);
        var result = PointingFitter.Fit(Measurements(e, Positions(70)), Wide);

        for (var i = 0; i < 6; i++) result.Terms[i].ShouldBe(truth[i], 1.0, $"term {i}");
    }

    [Fact]
    public void With_larger_terms_the_tolerance_is_one_second_plus_twice_the_model_error_the_test_computes_itself()
    {
        double[] truth = [1800, -1500, 1700, -1200, 1800, -900];
        var e = Errors(truth[0], truth[1], truth[2], truth[3], truth[4], truth[5]);
        var positions = Positions(80);
        var data = Measurements(e, positions);

        // The model error: the largest gap between the exact geometry and the first-order equations at the test's own points.
        var t = truth.Select(x => x * Arcsec).ToArray();
        double modelError = 0;
        foreach (var m in data)
        {
            var (ex, ey) = PointingModelEquations.OnSky(t, m.HourAngle, m.Declination);
            modelError = Math.Max(modelError, Math.Max(Math.Abs(ex - m.OnSkyRa), Math.Abs(ey - m.DeltaDeclination)) / Arcsec);
        }

        modelError.ShouldBeGreaterThan(1); // the exact geometry really does differ at 30 arcminutes
        var result = PointingFitter.Fit(data, Wide);
        for (var i = 0; i < 6; i++) result.Terms[i].ShouldBe(truth[i], 1.0 + 2 * modelError, $"term {i}");
    }

    [Fact]
    public void A_flexure_the_model_does_not_have_is_not_absorbed_into_the_six_terms_but_left_in_the_residuals()
    {
        var e = Errors(0, 0, 0, 0, 0, 0);
        e.FlexureArcseconds = 120;
        var result = PointingFitter.Fit(Measurements(e, Positions(70)), new PointingFitSettings { LeaveOneOut = false });

        result.RmsArcsec.ShouldBeGreaterThan(5);
    }

    [Fact]
    public void With_no_errors_every_measurement_is_exactly_zero()
    {
        var e = Errors(0, 0, 0, 0, 0, 0);
        var data = Measurements(e, Positions(70));
        data.ShouldAllBe(m => Math.Abs(m.DeltaHourAngle) < 1e-12 && Math.Abs(m.DeltaDeclination) < 1e-12);
    }
}
