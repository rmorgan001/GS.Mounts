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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Park, home, sync, guiding and the ASCOM state rules.</summary>
public sealed class PointingLayerStateTests
{
    private static Func<SlotSettings, SlotSettings> ParkAt(double x, double y) => s => s with
    {
        Park = s.Park with { Name = "Roof", Positions = [new ParkPosition("Roof", new(x, y))] }
    };

    [Fact]
    public async Task Parking_moves_to_the_park_position_and_saves_the_state()
    {
        using var h = new LayerHarness(slot: ParkAt(60, 70));
        h.SlewTo(h.At(1, 20));
        h.Run.Reset();

        var parking = h.Layer.Park();

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.AtPark.ShouldBeFalse();
        h.Layer.SlewState.ShouldBe(SlewState.Park);
        h.Run.Set();
        await parking;
        h.WaitWhileSlewing();
        h.Layer.AtPark.ShouldBeTrue();
        h.Layer.Tracking.ShouldBeFalse();
        h.Position().Axis1Degrees.ShouldBe(60, 0.01);
        h.Position().Axis2Degrees.ShouldBe(70, 0.01);
        h.ParkChanges.ShouldBe([true]);
    }

    [Fact]
    public void A_resync_sets_the_position_to_a_park_position_without_moving_and_keeps_tracking()
    {
        using var h = new LayerHarness(slot: ParkAt(60, 70));
        h.SlewTo(h.At(1, 20));
        h.Layer.Tracking = true;

        h.Layer.ReSyncToPark(new AxisPosition(60, 70));

        h.Position().Axis1Degrees.ShouldBe(60, 0.01);
        h.Position().Axis2Degrees.ShouldBe(70, 0.01);
        h.Layer.AtPark.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_resync_to_home_puts_the_position_at_home()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(1, 20));

        h.Layer.ReSyncToHome();

        h.Layer.AtHome.ShouldBeTrue();
    }

    [Fact]
    public async Task A_resync_is_refused_while_the_mount_is_parked_or_slewing()
    {
        using var h = new LayerHarness(slot: ParkAt(60, 70));
        h.SlewTo(h.At(1, 20));
        h.Run.Reset();
        _ = h.Layer.SlewToCoordinatesAsync(h.At(2, 25));
        Should.Throw<InvalidOperationException>(() => h.Layer.ReSyncToHome());
        h.Run.Set();
        h.WaitWhileSlewing();

        await h.Layer.Park();
        h.WaitWhileSlewing();

        Should.Throw<MountParkedException>(() => h.Layer.ReSyncToHome());
    }

    [Fact]
    public async Task A_parked_mount_refuses_motion()
    {
        using var h = new LayerHarness(slot: ParkAt(60, 70));
        await h.Layer.Park();
        h.WaitWhileSlewing();
        var target = h.At(1, 20);
        h.Layer.TargetRightAscension = target.RightAscensionHours;
        h.Layer.TargetDeclination = target.DeclinationDegrees;
        h.Link.Sent.Clear();

        Action[] refused =
        [
            () => h.Layer.Tracking = true,
            () => h.Layer.SlewToCoordinates(target),
            () => h.Layer.SlewToTarget(),
            () => h.Layer.SlewToAltAz(new(150, 40)),
            () => h.Layer.MoveAxis(Axis.Axis1, 1),
            () => h.Layer.AbortSlew(),
            () => h.Layer.BeginAbortSlew(),
            () => h.Layer.FindHome(),
            () => h.Layer.AutoHome(),
            () => h.Layer.SyncToCoordinates(target),
            () => h.Layer.SyncToTarget(),
            () => h.Layer.SyncToAltAz(new(150, 40)),
            () => h.Layer.PulseGuide(GuideDirection.North, 100),
            () => h.Layer.SideOfPier = PierSide.West
        ];
        foreach (var action in refused) Should.Throw<MountParkedException>(action);

        h.Link.Sent.ShouldNotContain(c => c.StartsWith("gototarget") || c.StartsWith("tracking") || c.StartsWith("setdegrees"));
        h.Layer.Park().IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public async Task Changing_rates_while_not_tracking_commands_nothing()
    {
        using var h = new LayerHarness();
        await h.Layer.Park();
        h.WaitWhileSlewing();
        h.Link.Sent.Clear();

        h.Layer.TrackingRate = TrackingRate.Lunar;
        h.Layer.TrackingRate = TrackingRate.Sidereal;
        h.Layer.RightAscensionRate = 0.1;
        h.Layer.DeclinationRate = 0.1;

        h.Link.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task Motion_and_unpark_are_refused_during_a_park()
    {
        using var h = new LayerHarness(slot: ParkAt(60, 70));
        h.Run.Reset();
        var parking = h.Layer.Park();

        Action[] refused =
        [
            () => h.Layer.Unpark(),
            () => h.Layer.Tracking = true,
            () => h.Layer.SlewToAltAz(new(150, 40)),
            () => h.Layer.MoveAxis(Axis.Axis1, 1),
            () => h.Layer.FindHome(),
            () => h.Layer.PulseGuide(GuideDirection.North, 100),
            () => h.Layer.SyncToAltAz(new(150, 40)),
            () => h.Layer.SetPark()
        ];
        foreach (var action in refused) Should.Throw<InvalidOperationException>(action);
        h.Layer.Park().ShouldBeSameAs(parking);

        h.Run.Set();
        await parking;
        h.Layer.AtPark.ShouldBeTrue();
    }

    [Fact]
    public async Task Abort_cancels_a_park()
    {
        using var h = new LayerHarness(slot: ParkAt(10, 20));
        h.Run.Reset();
        var parking = h.Layer.Park();
        h.Clock.Advance(3);

        await h.Interrupt(parking, h.Layer.AbortSlew);

        h.Layer.AtPark.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.LastError.ShouldBeNull();
        h.ParkChanges.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, true, true)]
    [InlineData(AlignmentMode.Polar, true, true)]
    [InlineData(AlignmentMode.AltAz, true, false)]
    [InlineData(AlignmentMode.GermanPolar, false, false)]
    public async Task Unpark_starts_tracking_when_wanted_on_an_equatorial_mount(
        AlignmentMode mode, bool wanted, bool tracking)
    {
        using var h = new LayerHarness(mode, slot: s => s with { Park = s.Park with { TrackAfterUnpark = wanted } });
        await h.Layer.Park();
        h.WaitWhileSlewing();

        h.Layer.Unpark();

        h.Layer.AtPark.ShouldBeFalse();
        h.Layer.Tracking.ShouldBe(tracking);
        (h.Layer.DesiredRate(Axis.Axis1) != 0).ShouldBe(tracking);
        h.ParkChanges.ShouldBe([true, false]);
    }

    // A poll sent before a sync describes a position that no longer exists.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_update_from_a_poll_older_than_a_sync_is_ignored(bool older)
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(h.At(1, 20));
        var sent = h.Clock.GetTimestamp();
        var before = h.Position();
        h.Clock.Advance(3);
        h.Layer.SyncToCoordinates(h.At(1.5, 25));
        h.Clock.Advance(3);
        h.Link.Sent.Clear();

        h.Layer.Update(before, older ? sent : h.Clock.GetTimestamp());

        h.Link.Sent.Any(c => c.StartsWith("tracking")).ShouldBe(!older);
    }

    [Fact]
    public async Task Set_park_saves_the_present_position()
    {
        using var h = new LayerHarness(slot: ParkAt(60, 70));
        h.SlewTo(h.At(1, 20));
        h.Layer.Tracking = false;
        var here = h.Position();
        AxisPosition? saved = null;
        h.Layer.ParkPositionChanged += (_, position) => saved = position;

        h.Layer.SetPark();
        saved.ShouldBe(here);
        h.Layer.SlewToAltAz(new(150, 40));
        await h.Layer.Park();

        h.Position().Axis1Degrees.ShouldBe(here.Axis1Degrees, 0.01);
        h.Position().Axis2Degrees.ShouldBe(here.Axis2Degrees, 0.01);
    }

    [Theory]
    [MemberData(nameof(PointingLayerTrackingTests.Mounts), MemberType = typeof(PointingLayerTrackingTests))]
    public async Task Find_home_returns_at_once_and_ends_at_home(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        h.SlewTo(h.At(1, latitude > 0 ? 20 : -5));
        h.Run.Reset();

        var homing = h.Layer.FindHome();

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.SlewState.ShouldBe(SlewState.Home);
        h.Layer.AtHome.ShouldBeFalse();
        h.Run.Set();
        await homing;
        h.WaitWhileSlewing();
        h.Layer.AtHome.ShouldBeTrue();
        h.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public async Task Abort_cancels_find_home()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(3, 20));
        h.Run.Reset();
        var homing = h.Layer.FindHome();

        await h.Interrupt(homing, h.Layer.AbortSlew);

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.LastError.ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(PointingLayerTrackingTests.Mounts), MemberType = typeof(PointingLayerTrackingTests))]
    public void Sync_moves_the_pointing_and_tracking_carries_on(AlignmentMode mode, double latitude)
    {
        using var h = new LayerHarness(mode, latitude);
        var target = h.At(1, latitude > 0 ? 20 : -5);
        h.SlewTo(target);
        var elsewhere = new EquatorialCoordinates(
            Angles.Normalize24(target.RightAscensionHours + 0.1), target.DeclinationDegrees + 1);

        h.Layer.SyncToCoordinates(elsewhere);

        h.ErrorArcseconds(elsewhere).ShouldBeLessThan(5);
        h.Layer.Tracking.ShouldBeTrue();
        h.Layer.TargetDeclination.ShouldBe(elsewhere.DeclinationDegrees);
        h.Elapse(300);
        h.ErrorArcseconds(elsewhere).ShouldBeLessThan(8);
    }

    [Fact]
    public void Sync_converts_J2000_and_respects_the_sync_limit()
    {
        using var h = new LayerHarness(slot: s => s with { EquatorialSystem = EquatorialSystem.J2000 });
        var target = h.At(1, 20);
        h.Layer.Tracking = true;
        h.Layer.SlewToCoordinates(target with
        {
            RightAscensionHours = Angles.Normalize24(target.RightAscensionHours - 1)
        });

        h.Layer.SyncToCoordinates(new(Angles.Normalize24(target.RightAscensionHours - 1), 22));

        h.ErrorArcseconds(target with { DeclinationDegrees = 22 }).ShouldBeLessThan(5);
        Should.Throw<SyncRefusedException>(() => h.Layer.SyncToCoordinates(new(target.RightAscensionHours, -40)));
    }

    [Theory]
    [InlineData(AlignmentMode.GermanPolar)]
    [InlineData(AlignmentMode.AltAz)]
    public void Horizontal_sync_needs_tracking_off(AlignmentMode mode)
    {
        using var h = new LayerHarness(mode);
        h.Layer.SlewToAltAz(new(150, 40));

        h.Layer.SyncToAltAz(new(151, 41));

        h.Horizontal().AzimuthDegrees.ShouldBe(151, 1e-3);
        h.Horizontal().AltitudeDegrees.ShouldBe(41, 1e-3);
        h.Layer.Tracking = true;
        Should.Throw<SyncRefusedException>(() => h.Layer.SyncToAltAz(new(151, 41)));
    }

    [Fact]
    public void Sync_is_refused_while_slewing()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));

        Should.Throw<InvalidOperationException>(() => h.Layer.SyncToCoordinates(h.At(3, 20)));

        slew.IsCompleted.ShouldBeFalse();
    }

    // Signs as GSServer's PulseGuide with the simulator.
    [Theory]
    [InlineData(51.5, 3, GuideDirection.East, Axis.Axis1, -1)]
    [InlineData(51.5, 3, GuideDirection.West, Axis.Axis1, 1)]
    [InlineData(-33, 3, GuideDirection.East, Axis.Axis1, 1)]
    [InlineData(-33, 3, GuideDirection.West, Axis.Axis1, -1)]
    [InlineData(51.5, 3, GuideDirection.North, Axis.Axis2, 1)]
    [InlineData(51.5, 3, GuideDirection.South, Axis.Axis2, -1)]
    [InlineData(51.5, -3, GuideDirection.North, Axis.Axis2, -1)]
    [InlineData(-33, 3, GuideDirection.North, Axis.Axis2, -1)]
    [InlineData(-33, -3, GuideDirection.North, Axis.Axis2, 1)]
    public void A_guide_pulse_drives_the_right_axis_the_right_way(
        double latitude, double hourAngle, GuideDirection direction, Axis axis, int sign)
    {
        using var h = new LayerHarness(latitude: latitude);
        h.SlewTo(h.At(hourAngle, latitude > 0 ? 20 : -20));

        h.Layer.PulseGuide(direction, 500);

        h.Pulses.Started.ShouldHaveSingleItem()
            .ShouldBe((axis, sign * h.Options.GuideRateRightAscensionDegreesPerSecond, 500));
        h.Layer.IsPulseGuiding.ShouldBeTrue();
    }

    // Whatever the signs, a pulse must move the pointing north or east on the sky.
    [Theory]
    [MemberData(nameof(PointingLayerTrackingTests.Mounts), MemberType = typeof(PointingLayerTrackingTests))]
    public void A_pulse_moves_the_sky_position(AlignmentMode mode, double latitude)
    {
        foreach (var (direction, ra, dec) in new[]
                 {
                     (GuideDirection.North, 0, 1), (GuideDirection.South, 0, -1),
                     (GuideDirection.East, 1, 0), (GuideDirection.West, -1, 0)
                 })
        {
            using var h = new LayerHarness(mode, latitude);
            var target = h.At(1, latitude > 0 ? 20 : -5);
            h.SlewTo(target);
            h.Elapse(30);
            var before = h.Pointing();
            var rate = h.Options.GuideRateRightAscensionDegreesPerSecond;

            h.Layer.PulseGuide(direction, 4000);
            if (mode != AlignmentMode.AltAz)
            {
                // The fake pulse control only records, so apply the pulse as the worker would.
                var (axis, guide, ms) = h.Pulses.Started[0];
                h.Driver.PulseStart(axis, guide);
                h.Clock.Advance(ms / 1000.0);
                h.Driver.PulseRestore(axis, h.Layer.DesiredRate(axis));
                h.Pulses.Finish(axis);
            }
            h.Elapse(20, step: 0.1);

            var after = h.Pointing();
            var movedRa = Angles.Normalize12(after.RightAscensionHours - before.RightAscensionHours) * 15;
            var movedDec = after.DeclinationDegrees - before.DeclinationDegrees;
            movedRa.ShouldBe(ra * rate * 4, 0.0015, $"{direction} RA");
            movedDec.ShouldBe(dec * rate * 4, 0.0015, $"{direction} Dec");
            h.Layer.IsPulseGuiding.ShouldBeFalse();
        }
    }

    [Fact]
    public void An_altazimuth_pulse_lasts_for_its_duration_and_a_second_on_the_axis_is_refused()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);
        h.SlewTo(h.At(1, 20));

        h.Layer.PulseGuide(GuideDirection.North, 2000);

        h.Layer.IsPulseGuiding.ShouldBeTrue();
        Should.Throw<InvalidOperationException>(() => h.Layer.PulseGuide(GuideDirection.South, 100));
        h.Layer.PulseGuide(GuideDirection.East, 100); // the other axis is free
        h.Elapse(2.5, step: 0.1);
        h.Layer.IsPulseGuiding.ShouldBeFalse();
        h.Pulses.Started.ShouldBeEmpty();
    }

    [Fact]
    public void Guide_pulses_are_checked()
    {
        using var h = new LayerHarness();
        Should.Throw<InvalidOperationException>(() => h.Layer.PulseGuide(GuideDirection.North, 100)); // not tracking
        h.SlewTo(h.At(1, 20));

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.PulseGuide(GuideDirection.North, -1));
        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.PulseGuide(GuideDirection.North, 30_001));
        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.PulseGuide((GuideDirection)7, 100));
        h.Layer.PulseGuide(GuideDirection.North, 0);
        h.Pulses.Started.ShouldBeEmpty();

        h.Layer.MoveAxis(Axis.Axis1, 0.1);
        Should.Throw<InvalidOperationException>(() => h.Layer.PulseGuide(GuideDirection.North, 100)); // slewing
    }

    [Fact]
    public void A_slew_cancels_a_pulse()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(1, 20));
        h.Layer.PulseGuide(GuideDirection.North, 20_000);

        h.Layer.SlewToCoordinates(h.At(2, 20));

        h.Pulses.Cancelled.ShouldBe(1);
        h.Layer.IsPulseGuiding.ShouldBeFalse();
    }

    [Fact]
    public void Guide_rates_can_be_set()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(1, 20));

        h.Layer.GuideRateRightAscension = 0.001;
        h.Layer.GuideRateDeclination = 0.002;
        h.Layer.PulseGuide(GuideDirection.North, 100);

        Math.Abs(h.Pulses.Started[0].Rate).ShouldBe(0.002);
        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.GuideRateRightAscension = -1);
        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.GuideRateDeclination = double.NaN);
    }

    public static TheoryData<string> Switchable => new(typeof(MountCapabilities).GetProperties()
        .Where(p => p.PropertyType == typeof(bool)).Select(p => p.Name));

    [Theory]
    [MemberData(nameof(Switchable))]
    public void A_switched_off_capability_is_refused(string name)
    {
        var capabilities = new MountCapabilities();
        typeof(MountCapabilities).GetProperty(name)!.SetValue(capabilities, false);
        using var h = new LayerHarness(
            simulator: new SimulatorSettings { Capabilities = capabilities }, start: true);
        if (name is not (nameof(MountCapabilities.CanSetTracking))) h.Layer.Tracking = name is not
            (nameof(MountCapabilities.CanSlewAltAz) or nameof(MountCapabilities.CanSlewAltAzAsync)
                or nameof(MountCapabilities.CanSyncAltAz));
        var target = h.At(0.5, 20);
        Action action = name switch
        {
            nameof(MountCapabilities.CanFindHome) => () => h.Layer.FindHome(),
            nameof(MountCapabilities.CanPark) => () => h.Layer.Park(),
            nameof(MountCapabilities.CanUnpark) => () => h.Layer.Unpark(),
            nameof(MountCapabilities.CanSetPark) => () => h.Layer.SetPark(),
            nameof(MountCapabilities.CanPulseGuide) => () => h.Layer.PulseGuide(GuideDirection.North, 1),
            nameof(MountCapabilities.CanSetGuideRates) => () => h.Layer.GuideRateDeclination = 0.001,
            nameof(MountCapabilities.CanSetTracking) => () => h.Layer.Tracking = true,
            nameof(MountCapabilities.CanSetRightAscensionRate) => () => h.Layer.RightAscensionRate = 0.1,
            nameof(MountCapabilities.CanSetDeclinationRate) => () => h.Layer.DeclinationRate = 0.1,
            nameof(MountCapabilities.CanSetPierSide) => () => h.Layer.SideOfPier = PierSide.West,
            nameof(MountCapabilities.CanSlew) => () => h.Layer.SlewToCoordinates(target),
            nameof(MountCapabilities.CanSlewAsync) => () => h.Layer.SlewToCoordinatesAsync(target),
            nameof(MountCapabilities.CanSlewAltAz) => () => h.Layer.SlewToAltAz(new(150, 40)),
            nameof(MountCapabilities.CanSlewAltAzAsync) => () => h.Layer.SlewToAltAzAsync(new(150, 40)),
            nameof(MountCapabilities.CanSync) => () => h.Layer.SyncToCoordinates(target),
            nameof(MountCapabilities.CanSyncAltAz) => () => h.Layer.SyncToAltAz(new(150, 40)),
            nameof(MountCapabilities.CanMoveAxis1) => () => h.Layer.MoveAxis(Axis.Axis1, 1),
            nameof(MountCapabilities.CanMoveAxis2) => () => h.Layer.MoveAxis(Axis.Axis2, 1),
            _ => throw new InvalidOperationException($"No test for {name}")
        };

        Should.Throw<CapabilityException>(action);
    }
}
