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
public sealed class TimeTests
{
    private const double Second = 1.0 / 3600;

    private static double Hms(int h, int m, double s) => h + m / 60.0 + s / 3600;

    private static DateTime Utc(int y, int mo, int d, int h = 0, int mi = 0, int s = 0) =>
        new(y, mo, d, h, mi, s, DateTimeKind.Utc);

    [Fact]
    public void Julian_date_of_the_J2000_epoch() =>
        JulianDate.FromUtc(Utc(2000, 1, 1, 12)).ShouldBe(2451545.0, 1e-9);

    [Fact] // example 7.a
    public void Julian_date_of_the_Sputnik_launch() =>
        JulianDate.FromUtc(Utc(1957, 10, 4, 19, 26, 24)).ShouldBe(2436116.31, 1e-6);

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Julian_date_refuses_times_that_are_not_UTC(DateTimeKind kind) =>
        Should.Throw<ArgumentException>(() => JulianDate.FromUtc(new DateTime(2026, 1, 1, 0, 0, 0, kind)));

    [Fact] // example 12.a
    public void Greenwich_mean_sidereal_time_at_midnight() =>
        SiderealTime.GreenwichMeanHours(JulianDate.FromUtc(Utc(1987, 4, 10)))
            .ShouldBe(Hms(13, 10, 46.3668), 0.001 * Second);

    [Fact] // example 12.b
    public void Greenwich_mean_sidereal_time_in_the_evening() =>
        SiderealTime.GreenwichMeanHours(JulianDate.FromUtc(Utc(1987, 4, 10, 19, 21)))
            .ShouldBe(Hms(8, 34, 57.0896), 0.001 * Second);

    [Fact] // example 12.a, apparent; the short nutation series is good to about 0.03 s
    public void Apparent_sidereal_time_includes_nutation() =>
        SiderealTime.LocalApparentHours(JulianDate.FromUtc(Utc(1987, 4, 10)), 0)
            .ShouldBe(Hms(13, 10, 46.1351), 0.05 * Second);

    [Theory]
    [InlineData(15.0, 1.0)]
    [InlineData(-15.0, -1.0)]
    [InlineData(180.0, 12.0)]
    public void Local_sidereal_time_adds_east_longitude(double longitude, double hours)
    {
        var jd = JulianDate.FromUtc(Utc(1987, 4, 10));
        var expected = Angles.Normalize24(SiderealTime.GreenwichMeanHours(jd) + hours);

        SiderealTime.LocalMeanHours(jd, longitude).ShouldBe(expected, 1e-9);
    }

    [Theory]
    [InlineData(5.0, 3.0, 2.0)]
    [InlineData(1.0, 23.0, 2.0)]
    [InlineData(23.0, 1.0, -2.0)]
    public void Hour_angle_is_sidereal_time_minus_right_ascension(double lst, double ra, double expected) =>
        SiderealTime.HourAngleHours(lst, ra).ShouldBe(expected, 1e-12);
}
