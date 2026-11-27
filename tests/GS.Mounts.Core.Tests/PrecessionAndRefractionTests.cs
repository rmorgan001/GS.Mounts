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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Reference values are the worked examples in Meeus, Astronomical Algorithms, 2nd edition.</summary>
public sealed class PrecessionAndRefractionTests
{
    // Example 21.b: theta Persei with proper motion applied, to 2028 November 13.19.
    private static readonly EquatorialCoordinates J2000 = new(41.054063 / 15, 49.227750);
    private static readonly EquatorialCoordinates OfDate = new(41.547214 / 15, 49.348483);
    private const double Date = 2462088.69;

    [Fact]
    public void Precesses_from_J2000_to_the_date()
    {
        var result = Precession.FromJ2000(J2000, Date);

        result.RightAscensionHours.ShouldBe(OfDate.RightAscensionHours, 2e-6 / 15);
        result.DeclinationDegrees.ShouldBe(OfDate.DeclinationDegrees, 2e-6);
    }

    [Theory]
    [InlineData(0.01, 0.0)]
    [InlineData(5.5, 22.0)]
    [InlineData(23.99, -75.0)]
    [InlineData(12.0, 89.0)]
    public void Precessing_back_returns_the_original_position(double ra, double dec)
    {
        var start = new EquatorialCoordinates(ra, dec);

        var back = Precession.ToJ2000(Precession.FromJ2000(start, Date), Date);

        back.RightAscensionHours.ShouldBe(ra, 1e-9);
        back.DeclinationDegrees.ShouldBe(dec, 1e-9);
    }

    [Fact] // example 16.a
    public void Refraction_from_apparent_altitude() =>
        (Refraction.FromApparentAltitude(0.5) * 60).ShouldBe(28.754, 0.001);

    [Fact] // example 16.a
    public void Refraction_from_true_altitude() =>
        (Refraction.FromTrueAltitude(0.5541) * 60).ShouldBe(24.618, 0.001);

    [Fact]
    public void Refraction_scales_with_pressure_and_temperature()
    {
        var standard = Refraction.FromTrueAltitude(30);

        Refraction.FromTrueAltitude(30, 505, 10).ShouldBe(standard / 2, 1e-12);
        Refraction.FromTrueAltitude(30, 1010, -10).ShouldBe(standard * 283 / 263, 1e-12);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(-5)]
    [InlineData(-90)]
    public void Refraction_is_never_negative_or_unbounded(double altitude)
    {
        Refraction.FromApparentAltitude(altitude).ShouldBeInRange(0, 1e-4);
        Refraction.FromTrueAltitude(altitude).ShouldBeInRange(0, 1e-4);
    }
}
