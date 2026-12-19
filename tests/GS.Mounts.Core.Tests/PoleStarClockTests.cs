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

/// <summary>The pole-star clock's own arithmetic: which star, where it is on the dial, and how that is written.</summary>
public sealed class PoleStarClockTests
{
    // A transform that puts the star where the test says, so that the clock's arithmetic is tested alone. The
    // transform's own accuracy is tested in the infrastructure tests, against an independent reference.
    private sealed class FixedTransform(double raHours, double decDegrees) : ICelestialTransform
    {
        public EquatorialCoordinates J2000ToTopocentric(EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false) =>
            new(raHours, decDegrees);

        public EquatorialCoordinates TopocentricToJ2000(EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false) =>
            topocentric;
    }

    // The Julian date, and so the sidereal time, depend on the moment; the star's right ascension is set from the
    // sidereal time at that moment so that the hour angle is what the test wants.
    private static PoleClockReading ReadAt(double hourAngleHours, double decDegrees, double latitude,
        PoleClockOptions? options = null)
    {
        var utc = new DateTime(2026, 12, 19, 22, 0, 0, DateTimeKind.Utc);
        var site = new ObservingSite(latitude, 0, 0);
        var sidereal = SiderealTime.LocalApparentHours(JulianDate.FromUtc(utc), 0);
        var ra = Angles.Normalize24(sidereal - hourAngleHours);
        return PoleStarClock.Read(new FixedTransform(ra, decDegrees), site, utc, options);
    }

    [Theory]
    [InlineData(PoleStarChoice.Auto, 51.5, PoleStar.Polaris)]
    [InlineData(PoleStarChoice.Auto, 0, PoleStar.Polaris)]
    [InlineData(PoleStarChoice.Auto, -33.9, PoleStar.SigmaOctantis)]
    [InlineData(PoleStarChoice.Polaris, -33.9, PoleStar.Polaris)]
    [InlineData(PoleStarChoice.SigmaOctantis, 51.5, PoleStar.SigmaOctantis)]
    public void The_star_is_chosen_by_hemisphere_unless_it_is_named(PoleStarChoice choice, double latitude, PoleStar expected) =>
        PoleStarClock.Choose(choice, latitude).ShouldBe(expected);

    [Fact]
    public void The_two_stars_are_where_the_specification_puts_them()
    {
        PoleStarClock.PolarisJ2000.RightAscensionHours.ShouldBe(2.530303, 1e-6);
        PoleStarClock.PolarisJ2000.DeclinationDegrees.ShouldBe(89.264111, 1e-6);
        PoleStarClock.SigmaOctantisJ2000.RightAscensionHours.ShouldBe(21.146361, 1e-6);
        PoleStarClock.SigmaOctantisJ2000.DeclinationDegrees.ShouldBe(-88.956389, 1e-6);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 270)]
    [InlineData(12, 180)]
    [InlineData(18, 90)]
    public void In_the_north_the_star_goes_round_the_pole_counterclockwise(double hourAngle, double expected) =>
        PoleStarClock.SkyAngle(hourAngle, 89).ShouldBe(expected, 1e-9);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(6, 90)]
    [InlineData(12, 180)]
    [InlineData(18, 270)]
    public void In_the_south_the_star_goes_round_the_pole_clockwise(double hourAngle, double expected) =>
        PoleStarClock.SkyAngle(hourAngle, -89).ShouldBe(expected, 1e-9);

    [Fact]
    public void The_reading_has_the_hour_angle_it_was_set_up_with()
    {
        var reading = ReadAt(15.07, 89.3, 51.5);

        reading.HourAngleHours.ShouldBe(15.07, 1e-9);
        reading.HourAngleText.ShouldBe("15h04m12s");
        reading.PolarDistanceDegrees.ShouldBe(0.7, 1e-9);
        reading.SkyAngleDegrees.ShouldBe(Angles.Normalize360(-15.07 * 15), 1e-9);
    }

    [Theory]
    [InlineData(0, ImageOrientation.Inverted, "6:00")]
    [InlineData(0, ImageOrientation.Erect, "12:00")]
    [InlineData(6, ImageOrientation.Inverted, "3:00")]
    [InlineData(6, ImageOrientation.Erect, "9:00")]
    [InlineData(6, ImageOrientation.Mirrored, "3:00")]
    [InlineData(3, ImageOrientation.Mirrored, "1:30")]
    public void The_sky_watcher_dial_shows_the_sky_as_the_polar_scope_does(double hourAngle, ImageOrientation orientation, string clock) =>
        ReadAt(hourAngle, 89.3, 51.5, new(Orientation: orientation)).ClockText.ShouldBe(clock);

    [Fact]
    public void The_direct_sky_view_ignores_the_polar_scope()
    {
        var options = new PoleClockOptions(Convention: ReticleConvention.DirectSkyView, Orientation: ImageOrientation.Inverted);

        ReadAt(0, 89.3, 51.5, options).ClockText.ShouldBe("12:00");
        ReadAt(6, 89.3, 51.5, options).ClockText.ShouldBe("9:00");
    }

    [Fact]
    public void A_custom_dial_is_turned_by_the_rotation()
    {
        var options = new PoleClockOptions(Convention: ReticleConvention.Custom, Orientation: ImageOrientation.Erect, CustomRotationDegrees: 90);

        ReadAt(0, 89.3, 51.5, options).ClockText.ShouldBe("3:00");
        ReadAt(0, 89.3, 51.5, options with { CustomRotationDegrees = -90 }).ClockText.ShouldBe("9:00");
    }

    [Theory]
    [InlineData(0, "12:00")]
    [InlineData(359.9, "12:00")]
    [InlineData(0.24, "12:00")]
    [InlineData(0.26, "12:01")]
    [InlineData(232, "7:44")]
    [InlineData(180, "6:00")]
    [InlineData(359.5, "11:59")]
    public void The_clock_reads_to_the_minute_and_twelve_is_the_top(double dial, string expected) =>
        new PoleClockReading(PoleStar.Polaris, 0, 89, 0, 0, 1, 0, dial, 0).ClockText.ShouldBe(expected);

    [Fact]
    public void Refraction_raises_the_pole_only_when_it_is_asked_for()
    {
        ReadAt(3, 89.3, 51.5).PoleRaiseDegrees.ShouldBe(0);

        var raised = ReadAt(3, 89.3, 51.5, new(Refraction: true)).PoleRaiseDegrees;

        raised.ShouldBeInRange(0.01, 0.03);
        ReadAt(3, -89.3, -51.5, new(Refraction: true)).PoleRaiseDegrees.ShouldBe(raised, 1e-9);
    }

    [Fact]
    public void A_time_that_is_not_utc_is_refused() =>
        Should.Throw<ArgumentException>(() => PoleStarClock.Read(new FixedTransform(1, 89),
            new ObservingSite(51.5, 0, 0), new DateTime(2026, 1, 1)));
}
