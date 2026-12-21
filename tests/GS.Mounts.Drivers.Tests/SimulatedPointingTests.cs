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
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>The simulator's exact geometry against the pointing model's first-order equations: the independent check of every sign (spec section 15).</summary>
public sealed class SimulatedPointingTests
{
    private const double Arcsec = Math.PI / 180 / 3600;
    private const double Deg = Math.PI / 180;
    private static readonly double Latitude = 45 * Deg;

    private static SimulatedPointingErrors Errors(double ih = 0, double id = 0, double ch = 0, double np = 0, double ma = 0, double me = 0) => new()
    {
        IndexHourAngleArcseconds = ih,
        IndexDeclinationArcseconds = id,
        ConeArcseconds = ch,
        NonPerpendicularArcseconds = np,
        PolarAzimuthArcseconds = ma,
        PolarElevationArcseconds = me,
    };

    private static double[] Terms(SimulatedPointingErrors e) =>
        [e.IndexHourAngleArcseconds * Arcsec, e.IndexDeclinationArcseconds * Arcsec, e.ConeArcseconds * Arcsec,
            e.NonPerpendicularArcseconds * Arcsec, e.PolarAzimuthArcseconds * Arcsec, e.PolarElevationArcseconds * Arcsec];

    [Fact]
    public void With_no_errors_the_mount_reads_what_the_sky_is()
    {
        var m = SimulatedPointing.Measure(new SimulatedPointingErrors(), Latitude, 0.7, 0.4, flipped: false);

        m.DeltaHourAngle.ShouldBe(0, 1e-13);
        m.DeltaDeclination.ShouldBe(0, 1e-13);
    }

    [Fact]
    public void Reading_inverts_the_true_sky_position()
    {
        var e = Errors(300, -200, 150, 90, 400, -350);
        var (hRead, dRead) = SimulatedPointing.Reading(e, Latitude, 1.1, 0.3, flipped: false);
        var (h, d) = SimulatedPointing.TrueSky(e, Latitude, hRead, dRead);

        h.ShouldBe(1.1, 1e-12);
        d.ShouldBe(0.3, 1e-12);
    }

    public static TheoryData<int> Terms6 => [0, 1, 2, 3, 4, 5];

    [Theory]
    [MemberData(nameof(Terms6))]
    public void Each_term_alone_matches_the_equations_on_both_pier_sides(int term)
    {
        var values = new double[6];
        values[term] = 150; // arcseconds, well inside the first-order range
        var e = Errors(values[0], values[1], values[2], values[3], values[4], values[5]);
        var t = Terms(e);

        foreach (var flipped in new[] { false, true })
            foreach (var (h, dec) in new[] { (0.4, 0.3), (-1.3, 0.8), (2.2, -0.5), (-0.2, 1.0), (1.7, 0.1) })
            {
                var m = SimulatedPointing.Measure(e, Latitude, h, dec, flipped);
                var (dh, dd) = PointingModelEquations.Errors(t, m.HourAngle, m.Declination);

                (m.DeltaHourAngle / Arcsec).ShouldBe(dh / Arcsec, 0.2, $"term {term} flipped {flipped} at {h},{dec}: delta h");
                (m.DeltaDeclination / Arcsec).ShouldBe(dd / Arcsec, 0.2, $"term {term} flipped {flipped} at {h},{dec}: delta dec");
            }
    }

    [Fact]
    public void All_six_terms_together_match_the_equations_to_the_second_order_on_both_pier_sides()
    {
        var e = Errors(120, -90, 110, 80, 130, -100);
        var t = Terms(e);
        foreach (var flipped in new[] { false, true })
            foreach (var (h, dec) in new[] { (0.4, 0.3), (-1.3, 0.8), (2.2, -0.5), (-0.2, 1.0) })
            {
                var m = SimulatedPointing.Measure(e, Latitude, h, dec, flipped);
                var (dh, dd) = PointingModelEquations.Errors(t, m.HourAngle, m.Declination);

                (m.DeltaHourAngle / Arcsec).ShouldBe(dh / Arcsec, 0.5);
                (m.DeltaDeclination / Arcsec).ShouldBe(dd / Arcsec, 0.5);
            }
    }

    [Fact]
    public void Refraction_lifts_the_sky_towards_the_zenith_by_the_set_amount()
    {
        // 57 arcseconds at 45 degrees altitude. At the meridian, on a star at declination 0 and latitude 45, the altitude is 45 degrees.
        var e = new SimulatedPointingErrors { RefractionArcseconds = 57 };
        var m = SimulatedPointing.Measure(e, Latitude, 0, 0, flipped: false);

        // On the meridian south of the zenith, the zenith is towards higher declination: the reading is 57 arcseconds north of the geometric position.
        (m.DeltaDeclination / Arcsec).ShouldBe(57, 0.2);
        m.DeltaHourAngle.ShouldBe(0, 1e-12);
    }

    [Fact]
    public void Flexure_sags_the_telescope_by_the_set_amount_times_the_cosine_of_the_altitude()
    {
        var e = new SimulatedPointingErrors { FlexureArcseconds = 100 };
        var m = SimulatedPointing.Measure(e, Latitude, 0, 0, flipped: false);

        // Altitude 45 degrees on the meridian: the star the telescope points at is 100 cos 45 = 70.7 arcseconds towards the horizon (south, lower declination)
        // of where the mount thinks, so the reading is that far north of the star.
        (m.DeltaDeclination / Arcsec).ShouldBe(100 * Math.Cos(45 * Deg), 0.2);
    }
}
