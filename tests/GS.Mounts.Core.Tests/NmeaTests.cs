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
using System.Globalization;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Reading a GPS receiver's sentences (ported from GSServer GpsHardware).</summary>
public sealed class NmeaTests
{
    private static readonly DateTime Pc = new(2026, 11, 28, 1, 5, 40, DateTimeKind.Utc);

    /// <summary>A sentence with its check sum.</summary>
    private static string Sentence(string body) =>
        $"${body}*{body.Aggregate(0, (sum, c) => sum ^ c).ToString("X2", CultureInfo.InvariantCulture)}\r\n";

    private static readonly string Gga =
        Sentence("GPGGA,010537,2934.2442,N,09816.2099,W,1,05,2.1,227.0,M,-22.2,M,,");

    private static readonly string Rmc =
        Sentence("GPRMC,010537.50,A,5055.739,S,00102.500,E,0.0,0.0,281126,,,A");

    [Fact]
    public void GGA_gives_place_height_and_time_of_day()
    {
        var fix = Nmea.Parse(Gga, gga: true, rmc: true, Pc).ShouldNotBeNull();

        fix.Tag.ShouldBe("$GPGGA");
        fix.LatitudeDeg.ShouldBe(29.57074, 1e-5);
        fix.LongitudeDeg.ShouldBe(-98.27017, 1e-5);
        fix.ElevationM.ShouldBe(227.0);
        fix.Utc.ShouldBe(new DateTime(2026, 11, 28, 1, 5, 37, DateTimeKind.Utc));
    }

    // Minutes past thirty must not round the degrees up (a fault GSServer records having had).
    [Fact]
    public void RMC_gives_place_and_date_but_no_height()
    {
        var fix = Nmea.Parse(Rmc, gga: true, rmc: true, Pc).ShouldNotBeNull();

        fix.LatitudeDeg.ShouldBe(-50.92898, 1e-5);
        fix.LongitudeDeg.ShouldBe(1.04167, 1e-5);
        fix.ElevationM.ShouldBeNull();
        fix.Utc.ShouldBe(new DateTime(2026, 11, 28, 1, 5, 37, 500, DateTimeKind.Utc));
    }

    // GGA gives no date: the one that puts it nearest the computer's time is meant.
    [Theory]
    [InlineData("235959", 29, 0, 0, 1, 28)]
    [InlineData("000001", 28, 23, 59, 59, 29)]
    public void Around_midnight_the_date_is_the_nearer_one(
        string time, int pcDay, int hour, int minute, int second, int day)
    {
        var pc = new DateTime(2026, 11, pcDay, hour, minute, second, DateTimeKind.Utc);

        var fix = Nmea.Parse(
            Sentence($"GPGGA,{time},2934.2442,N,09816.2099,W,1,05,2.1,227.0,M,-22.2,M,,"), true, true, pc)!;

        fix.Utc.Day.ShouldBe(day);
        Math.Abs((fix.Utc - pc).TotalSeconds).ShouldBeLessThan(5);
    }

    [Fact]
    public void Another_talker_is_read_too() =>
        Nmea.Parse(Sentence("GNGGA,010537,2934.2442,N,09816.2099,W,1,05,2.1,227.0,M,-22.2,M,,"), true, true, Pc)
            .ShouldNotBeNull();

    [Fact]
    public void Only_the_kinds_asked_for_are_read()
    {
        Nmea.Parse(Gga, gga: false, rmc: true, Pc).ShouldBeNull();
        Nmea.Parse(Rmc, gga: true, rmc: false, Pc).ShouldBeNull();
    }

    [Fact]
    public void A_wrong_check_sum_is_not_believed() =>
        Nmea.Parse(Gga.Replace("2934", "2935"), true, true, Pc).ShouldBeNull();

    [Theory]
    // No fix yet: quality 0, or a void RMC, or empty places.
    [InlineData("GPGGA,010537,2934.2442,N,09816.2099,W,0,00,,227.0,M,,M,,")]
    [InlineData("GPRMC,010537,V,2934.2442,N,09816.2099,W,0.0,0.0,281126,,,N")]
    [InlineData("GPGGA,010537,,,,,1,05,2.1,227.0,M,-22.2,M,,")]
    [InlineData("GPGGA,010537,2934.2442,N,09816.2099,W,1,05,2.1,,M,-22.2,M,,")]
    [InlineData("GPGGA,010537,9134.2442,N,09816.2099,W,1,05,2.1,227.0,M,-22.2,M,,")]
    [InlineData("GPGGA,010537,2934.2442,X,09816.2099,W,1,05,2.1,227.0,M,-22.2,M,,")]
    [InlineData("GPGSV,3,1,11,03,03,111,00,04,15,270,00,06,01,010,00,13,06,292,00")]
    public void What_is_not_a_fix_gives_nothing(string body) =>
        Nmea.Parse(Sentence(body), true, true, Pc).ShouldBeNull();

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("$GPGGA")]
    [InlineData("$GPGGA,1*")]
    [InlineData("$GPGGA,1*ZZ")]
    public void Rubbish_gives_nothing(string line) => Nmea.Parse(line, true, true, Pc).ShouldBeNull();
}
