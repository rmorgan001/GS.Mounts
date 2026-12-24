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
using GS.Mounts.Infrastructure.Astrometry;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

public sealed class CelestialTransformTests
{
    private const double Arcsecond = 1.0 / 3600;
    private static readonly ObservingSite Greenwich = new(51.4779, 0, 46);

    // Meeus examples 21.b and 23.a: theta Persei (J2000, proper motion applied) and its apparent place
    // on 2028 November 13.19. A star's topocentric place differs from it by under 0.4 arcseconds.
    private static readonly EquatorialCoordinates J2000 = new(41.054063 / 15, 49.227750);
    private static readonly DateTime Date = new(2028, 11, 13, 4, 33, 36, DateTimeKind.Utc);

    [Fact]
    public void Converts_J2000_to_the_apparent_place_of_date()
    {
        ICelestialTransform transform = new AscomCelestialTransform();

        var result = transform.J2000ToTopocentric(J2000, Greenwich, Date);

        (result.RightAscensionHours * 15).ShouldBe(41.559960, 1.5 * Arcsecond);
        result.DeclinationDegrees.ShouldBe(49.352069, 1.5 * Arcsecond);
    }

    [Theory]
    [InlineData(0.001, -75)]
    [InlineData(5.5, 22)]
    [InlineData(23.999, 60)]
    public void Converting_back_returns_the_J2000_place(double ra, double dec)
    {
        ICelestialTransform transform = new AscomCelestialTransform();

        var back = transform.TopocentricToJ2000(
            transform.J2000ToTopocentric(new(ra, dec), Greenwich, Date), Greenwich, Date);

        back.RightAscensionHours.ShouldBe(ra, 0.02 * Arcsecond / 15);
        back.DeclinationDegrees.ShouldBe(dec, 0.02 * Arcsecond);
    }

    [Fact]
    public void Refuses_a_time_that_is_not_UTC() =>
        Should.Throw<ArgumentException>(() => new AscomCelestialTransform()
            .J2000ToTopocentric(J2000, Greenwich, new DateTime(2028, 1, 1)));

    [Fact]
    public async Task Is_safe_to_share_between_threads()
    {
        var transform = new AscomCelestialTransform();
        var expected = transform.J2000ToTopocentric(J2000, Greenwich, Date);

        var results = await Task.WhenAll(Enumerable.Range(0, 32)
            .Select(_ => Task.Run(() => transform.J2000ToTopocentric(J2000, Greenwich, Date))));

        results.ShouldAllBe(r => r == expected);
    }

    // A site may be lower than the library takes: the Dead Sea shore is about 430 m below the sea.
    [Fact]
    public void A_site_below_the_librarys_range_is_converted()
    {
        var transform = new AscomCelestialTransform();
        var shore = new ObservingSite(31.5, 35.5, -430);

        var there = transform.J2000ToTopocentric(J2000, shore, Date, refraction: true);
        var back = transform.TopocentricToJ2000(there, shore, Date, refraction: true);

        back.DeclinationDegrees.ShouldBe(J2000.DeclinationDegrees, Arcsecond);
    }

    // The pointing model lifts a target by what this conversion adds: it must go up, by about what the sky does.
    [Fact]
    public void Refraction_lifts_a_star_towards_the_zenith()
    {
        ICelestialTransform transform = new AscomCelestialTransform();
        var lst = SiderealTime.LocalApparentHours(JulianDate.FromUtc(Date), Greenwich.LongitudeDegrees);
        double Altitude(EquatorialCoordinates at) => CoordinateTransforms.ToHorizontal(
            SiderealTime.HourAngleHours(lst, at.RightAscensionHours), at.DeclinationDegrees, Greenwich.LatitudeDegrees).AltitudeDegrees;
        var checkedStars = 0;

        // A spread of the sky; under 15 degrees the model takes no syncs, and over 70 there is too little to measure by.
        for (var hour = 0; hour < 24; hour += 2)
            foreach (var declination in new[] { -10, 20, 50 })
            {
                var plain = transform.J2000ToTopocentric(new(hour, declination), Greenwich, Date);
                var altitude = Altitude(plain);
                if (altitude is < 15 or > 70) continue;
                var lifted = Altitude(transform.J2000ToTopocentric(new(hour, declination), Greenwich, Date, refraction: true)) - altitude;
                var expected = Refraction.FromTrueAltitude(altitude, 1007, Greenwich.TemperatureC);
                lifted.ShouldBe(expected, expected * 0.15 + Arcsecond, $"RA {hour} h, declination {declination}");
                checkedStars++;
            }

        checkedStars.ShouldBeGreaterThan(8);
    }
}
