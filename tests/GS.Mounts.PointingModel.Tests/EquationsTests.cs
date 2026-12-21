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

public sealed class EquationsTests
{
    private const double Arcsec = Math.PI / 180 / 3600;

    private static double[] Terms(double ih = 0, double id = 0, double ch = 0, double np = 0, double ma = 0, double me = 0) =>
        [ih * Arcsec, id * Arcsec, ch * Arcsec, np * Arcsec, ma * Arcsec, me * Arcsec];

    [Fact]
    public void The_design_row_has_the_on_sky_form_of_section_5_1()
    {
        double h = 0.7, dec = 0.4;
        var (ex, ey) = PointingModelEquations.Rows(h, dec);

        ex.ShouldBe([Math.Cos(dec), 0, 1, Math.Sin(dec), Math.Sin(dec) * Math.Cos(h), Math.Sin(dec) * Math.Sin(h)], 1e-12);
        ey.ShouldBe([0, 1, 0, 0, -Math.Sin(h), Math.Cos(h)], 1e-12);
    }

    [Fact]
    public void Evaluating_the_terms_gives_the_mechanical_errors_of_section_5_1()
    {
        double h = -1.1, dec = 0.9;
        var t = Terms(ih: 100, id: -50, ch: 200, np: -80, ma: 300, me: 150);
        var (dh, ddec) = PointingModelEquations.Errors(t, h, dec);

        var expectedDh = t[0] + t[2] / Math.Cos(dec) + t[3] * Math.Tan(dec) + (t[4] * Math.Cos(h) + t[5] * Math.Sin(h)) * Math.Tan(dec);
        var expectedDdec = t[1] + t[5] * Math.Cos(h) - t[4] * Math.Sin(h);
        dh.ShouldBe(expectedDh, 1e-14);
        ddec.ShouldBe(expectedDdec, 1e-14);
    }

    [Fact]
    public void A_pole_above_the_true_pole_reads_the_declination_high_on_the_meridian_and_east_reads_it_low_in_the_west()
    {
        // ME > 0: at hour angle 0 the declination error is +ME. MA > 0: at hour angle +90 degrees (west) it is -MA.
        PointingModelEquations.Errors(Terms(me: 600), 0, 0.3).Dec.ShouldBe(600 * Arcsec, 1e-14);
        PointingModelEquations.Errors(Terms(ma: 600), Math.PI / 2, 0.3).Dec.ShouldBe(-600 * Arcsec, 1e-14);
    }

    // The polar terms again, this time against exact rotation geometry that does not use the fitter's equations:
    // the mount's pole is the true pole tilted by ME towards the zenith and MA towards the east, and the mount reads a
    // star's coordinates in that tilted frame. Frame: X to the meridian at the equator, Y to the west, Z to the pole.
    private static (double H, double Dec) ReadInTiltedFrame(double h, double dec, double ma, double me)
    {
        double[] v = [Math.Cos(dec) * Math.Cos(h), Math.Cos(dec) * Math.Sin(h), Math.Sin(dec)];
        // Rotation taking the true pole Z to the mount pole (me, -ma, 1): about the axis (ma, me, 0).
        var theta = Math.Sqrt(ma * ma + me * me);
        double[] k = [ma / theta, me / theta, 0];
        double c = Math.Cos(theta), s = Math.Sin(theta);
        // A star's coordinates in the mount frame are those of the star rotated the other way (Rodrigues, -theta).
        var kxv = new[] { k[1] * v[2] - k[2] * v[1], k[2] * v[0] - k[0] * v[2], k[0] * v[1] - k[1] * v[0] };
        var kv = k[0] * v[0] + k[1] * v[1] + k[2] * v[2];
        var r = new double[3];
        for (var i = 0; i < 3; i++) r[i] = v[i] * c - kxv[i] * s + k[i] * kv * (1 - c);
        return (Math.Atan2(r[1], r[0]), Math.Asin(r[2]));
    }

    [Theory]
    [InlineData(120, 0, 0.3, 0.2)]
    [InlineData(0, 120, -1.2, 0.5)]
    [InlineData(-90, 60, 2.0, -0.4)]
    [InlineData(100, -100, 1.0, 1.1)]
    [InlineData(-120, -45, -2.6, 0.9)]
    public void The_first_order_polar_terms_match_exact_rotation_geometry_to_a_second_of_arc(double maArcsec, double meArcsec, double h, double dec)
    {
        var ma = maArcsec * Arcsec;
        var me = meArcsec * Arcsec;
        var (hRead, decRead) = ReadInTiltedFrame(h, dec, ma, me);
        var dh = Wrap(hRead - h);
        var ddec = decRead - dec;

        var (dhEq, ddecEq) = PointingModelEquations.Errors(Terms(ma: maArcsec, me: meArcsec), h, dec);
        (dh / Arcsec).ShouldBe(dhEq / Arcsec, 0.2);
        (ddec / Arcsec).ShouldBe(ddecEq / Arcsec, 0.2);
    }

    [Fact]
    public void The_same_equations_hold_in_the_flipped_orientation()
    {
        // Flipped mechanical coordinates are (h + pi, pi - dec): the hour-angle error is unchanged, the declination error changes sign.
        double h = 0.8, dec = 0.5;
        var t = Terms(ma: 400, me: -250);
        var normal = PointingModelEquations.Errors(t, h, dec);
        var flipped = PointingModelEquations.Errors(t, h + Math.PI, Math.PI - dec);

        flipped.Hour.ShouldBe(normal.Hour, 1e-14);
        flipped.Dec.ShouldBe(-normal.Dec, 1e-14);
    }

    private static double Wrap(double a) => Math.Atan2(Math.Sin(a), Math.Cos(a));
}
