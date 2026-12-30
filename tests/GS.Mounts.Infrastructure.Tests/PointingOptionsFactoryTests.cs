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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.Infrastructure.Settings;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the pointing layer is built from (spec sections 9.2 and 14.1).</summary>
public sealed class PointingOptionsFactoryTests
{
    private static readonly ObservingSite Site = new(51.5, -1.5, 100);
    private static SlotSettings Slot => new() { Slot = 1, DriverId = "Simulator", Site = Site };

    private static PointingOptions From(SlotSettings slot, AlignmentMode mode = AlignmentMode.GermanPolar) =>
        PointingOptionsFactory.From(slot, mode, new MountCapabilities());

    [Fact]
    public void A_slot_with_only_a_site_gets_the_defaults()
    {
        var options = From(Slot);

        options.Geometry.ShouldBe(new GeometryOptions(AlignmentMode.GermanPolar, 51.5)
            with { HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15 });
        options.Site.ShouldBe(Site);
        options.HomePosition.ShouldBe(new AxisPosition(90, 90));
        options.ParkPosition.ShouldBe(new AxisPosition(90, 90));
        options.MinimumAltitudeDegrees.ShouldBeNull();
        options.AtPark.ShouldBeFalse();
        options.TrackAfterUnpark.ShouldBeTrue();
        options.SyncLimitDegrees.ShouldBe(30);
        options.EquatorialSystem.ShouldBe(EquatorialSystem.Topocentric);
        // GSServer's default guide rate: half the sidereal rate.
        options.GuideRateRightAscensionDegreesPerSecond.ShouldBe(15.0410671787 / 7200, 1e-12);
        options.GuideRateDeclinationDegreesPerSecond.ShouldBe(15.0410671787 / 7200, 1e-12);
    }

    [Fact]
    public void Saved_settings_are_used()
    {
        var slot = Slot with
        {
            SyncLimitDegrees = null, HomePosition = new AxisPosition(80, 70),
            Park = new ParkSettings
            {
                AtPark = true, TrackAfterUnpark = false, Name = "Roof",
                Positions = [new ParkPosition("Wall", new(1, 2)), new ParkPosition("Roof", new(3, 4))]
            },
            Limits = new LimitSettings(10, 15, 25), GuideRates = new GuideRateSettings(0.001, 0.002),
            EquatorialSystem = EquatorialSystem.J2000
        };

        var options = From(slot);

        options.HomePosition.ShouldBe(new AxisPosition(80, 70));
        options.ParkPosition.ShouldBe(new AxisPosition(3, 4));
        options.Geometry.HourAngleLimitEastDegrees.ShouldBe(15);
        options.Geometry.HourAngleLimitWestDegrees.ShouldBe(25);
        options.MinimumAltitudeDegrees.ShouldBe(10);
        options.AtPark.ShouldBeTrue();
        options.TrackAfterUnpark.ShouldBeFalse();
        options.SyncLimitDegrees.ShouldBeNull();
        options.GuideRateRightAscensionDegreesPerSecond.ShouldBe(0.001);
        options.GuideRateDeclinationDegreesPerSecond.ShouldBe(0.002);
        options.EquatorialSystem.ShouldBe(EquatorialSystem.J2000);
    }

    [Fact]
    public void The_option_and_the_move_go_to_the_geometry_and_the_margin_beside_the_tracking_limit()
    {
        var options = From(Slot with
        {
            Limits = new LimitSettings { GotoSideNearMeridian = GotoSide.Shortest, KeepSideMaxMoveDegrees = 3 },
            LimitActions = new LimitActionSettings { TrackingLimitDegrees = 4, TrackingLimitMarginMinutes = 20 }
        });

        options.Geometry.GotoSideNearMeridian.ShouldBe(GotoSide.Shortest);
        options.Geometry.KeepSideMaxMoveDegrees.ShouldBe(3);
        (options.TrackingLimitDegrees, options.TrackingLimitMarginMinutes).ShouldBe((4, 20));
    }

    [Fact]
    public void A_slot_that_says_nothing_of_the_three_keeps_the_side_with_a_margin_of_ten_minutes()
    {
        var options = From(Slot);

        options.Geometry.GotoSideNearMeridian.ShouldBe(GotoSide.KeepCurrent);
        options.Geometry.KeepSideMaxMoveDegrees.ShouldBe(5);
        options.TrackingLimitMarginMinutes.ShouldBe(10);
    }

    // GSServer's profiles give forks and altazimuth mounts different travel.
    [Theory]
    [InlineData(AlignmentMode.Polar, 115, -90, 90)]
    [InlineData(AlignmentMode.AltAz, 210, -10, 80)]
    public void Axis_travel_follows_the_mount_type(AlignmentMode mode, double x, double lower, double upper)
    {
        var geometry = From(Slot, mode).Geometry;

        geometry.AxisLimitXDegrees.ShouldBe(x);
        geometry.LowerLimitYDegrees.ShouldBe(lower);
        geometry.UpperLimitYDegrees.ShouldBe(upper);
    }

    [Theory]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    public void Saved_axis_travel_replaces_the_profile(AlignmentMode mode)
    {
        var geometry = From(Slot with { AxisTravel = new AxisTravelSettings(180, -20, 95) }, mode).Geometry;

        geometry.AxisLimitXDegrees.ShouldBe(180);
        geometry.LowerLimitYDegrees.ShouldBe(-20);
        geometry.UpperLimitYDegrees.ShouldBe(95);
    }

    [Theory]
    [InlineData(0, -90, 90)]
    [InlineData(361, -90, 90)]
    [InlineData(180, 50, 40)]
    [InlineData(180, -91, 90)]
    [InlineData(180, -90, 181)]
    public void Impossible_axis_travel_is_refused(double axis1, double lower, double upper) =>
        Should.Throw<SettingsException>(() => SettingsValidator.Validate(
            Slot with { AxisTravel = new AxisTravelSettings(axis1, lower, upper) }));

    [Fact]
    public void A_missing_park_name_gives_the_default_park()
    {
        var options = From(Slot with { Park = new ParkSettings { Name = "Gone", Positions = [new ParkPosition("Roof", new(3, 4))] } });

        options.ParkPosition.ShouldBe(new AxisPosition(90, 90));
    }

    [Fact]
    public void A_limit_that_names_Default_parks_at_the_mount_types_own_place()
    {
        static LimitActionSettings At(string name) => new()
        {
            Meridian = LimitAction.Park, MeridianPark = name, Horizon = LimitAction.Park, HorizonPark = name
        };
        var usual = new LimitPark("Default", new AxisPosition(90, 90), Usual: true);
        // The mount's own park is another place, which a limit that names Default is not to have.
        var roof = new ParkSettings { Name = "Roof", Positions = [new ParkPosition("Roof", new(3, 4))] };

        var options = From(Slot with { Park = roof, LimitActions = At("Default") });
        var gone = From(Slot with { LimitActions = At("Gone") });

        options.ParkPosition.ShouldBe(new AxisPosition(3, 4));
        options.MeridianPark.ShouldBe(usual);
        options.HorizonPark.ShouldBe(usual);
        // By the type the driver reports, and not the one the slot was saved with.
        From(Slot with { LimitActions = At("Default") }, AlignmentMode.AltAz).MeridianPark
            .ShouldBe(new LimitPark("Default", new AxisPosition(0, 0), Usual: true));
        gone.MeridianPark.ShouldBeNull();
        gone.HorizonPark.ShouldBeNull();
    }

    [Fact]
    public void A_site_is_required() =>
        Should.Throw<SettingsException>(() => From(Slot with { Site = null }));
}
