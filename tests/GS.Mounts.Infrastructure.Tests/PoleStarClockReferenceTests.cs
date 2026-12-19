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

/// <summary>
/// The pole-star clock with the real transform, against apparent places and sidereal times worked out independently
/// with the SOFA routines (ERFA: atci13, then gst06a), UT1 taken as UTC.
/// </summary>
public sealed class PoleStarClockReferenceTests
{
    // Latitude, longitude, the UTC time, then the reference apparent RA (h), Dec (deg), LAST (h) and HA (h).
    public sealed record Reference(
        double Lat, double Lon, DateTime Utc, double Ra, double Dec, double Last, double HourAngle);

    private static Reference Case(double lat, double lon, int y, int mo, int d, int h, int mi, int s,
        double ra, double dec, double last, double ha) =>
        new(lat, lon, new DateTime(y, mo, d, h, mi, s, DateTimeKind.Utc), ra, dec, last, ha);

    public static TheoryData<Reference> Cases => new(
        Case(51.4779, 0.0, 2026, 12, 19, 22, 0, 0, 3.145691096, 89.381216048, 3.900977601, 0.755286505),
        Case(40.0, -105.0, 2026, 6, 21, 4, 30, 0, 3.079477783, 89.371688856, 15.459556217, 12.380078434),
        Case(-33.87, 151.2, 2026, 3, 1, 12, 0, 0, 21.486693475, -88.844473053, 8.700581583, 11.213888108),
        Case(-45.0, 170.5, 2027, 9, 15, 8, 15, 30, 21.536577075, -88.840647613, 19.230071828, 21.693494753));

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_reading_matches_the_reference(Reference r)
    {
        var reading = PoleStarClock.Read(new AscomCelestialTransform(), new ObservingSite(r.Lat, r.Lon, 0), r.Utc);

        // Seconds of time are 15 arcseconds. Near the pole the right ascension is very sensitive to the place, so
        // the declination is compared to a fifth of an arcsecond and the times to a couple of seconds.
        reading.DeclinationDegrees.ShouldBe(r.Dec, 0.2 / 3600);
        reading.RightAscensionHours.ShouldBe(r.Ra, 2.0 / 3600);
        reading.LocalApparentSiderealHours.ShouldBe(r.Last, 0.1 / 3600);
        reading.HourAngleHours.ShouldBe(r.HourAngle, 2.0 / 3600);
    }

    [Fact]
    public void The_reading_is_within_two_minutes_of_clock_time_of_the_reference()
    {
        // The release test asks for two minutes on the dial; the reference moves it by far less.
        var utc = new DateTime(2026, 12, 19, 22, 0, 0, DateTimeKind.Utc);
        var reading = PoleStarClock.Read(new AscomCelestialTransform(), new ObservingSite(51.4779, 0, 0), utc,
            new(Orientation: ImageOrientation.Erect));

        var reference = PoleStarClock.SkyAngle(0.755286505, 89.381216048);

        Math.Abs(Angles.Normalize12((reading.DialAngleDegrees - reference) / 30)).ShouldBeLessThan(1.0 / 60);
    }
}
