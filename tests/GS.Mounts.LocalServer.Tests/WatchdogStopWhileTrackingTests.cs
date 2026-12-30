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
using System.Text.Json.Nodes;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The watchdog's stop of a MoveAxis on a mount that is tracking fast: the axis goes back to tracking, and that is
/// not the move still running (docs/specs/client-watchdog.md).
/// </summary>
[Trait("Category", "Slow")]
public sealed class WatchdogStopWhileTrackingTests : IDisposable
{
    private readonly SessionHarness _h = new(withAlerts: true);
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public WatchdogStopWhileTrackingTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        GC.KeepAlive(_telescope);
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountSession Session => _h.Session(1);

    // A telescope that is no longer referred to is collected, and lets the mount go: in a Release build that may be in
    // the middle of a test, after its last use there. So the class refers to it until the test is over.
    private Telescope1? _telescope;

    private Telescope1 Connect(Func<SlotSettings, SlotSettings>? change = null)
    {
        _h.Configure(1, s => (change?.Invoke(s) ?? s) with
        {
            Watchdog = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = 120 }
        });
        var telescope = new Telescope1(_context) { Connected = true };
        _telescope = telescope;
        if (telescope.AtPark) telescope.Unpark();
        return telescope;
    }

    private WatchdogTarget Target() => new(Session, Session.Mount);

    // Where the mount is now, by a read of it.
    private MountSnapshot Fresh()
    {
        Session.Mount.State.Refresh();
        return Session.Mount.State.Read();
    }

    // How fast the axis turns now, by two reads. At least half a second apart, so it is never less than it says.
    // The sleep cannot fail a test on a slow computer, which only lengthens it: what this gives is then too large,
    // and the tests hold it to a lower limit alone. It is what they take the mount to be doing before they begin,
    // not what they show.
    private double Speed(Axis axis)
    {
        double At() => axis == Axis.Axis1 ? Fresh().Axis1.Degrees : Fresh().Axis2.Degrees;
        var first = At();
        Thread.Sleep(500);
        return Math.Abs(At() - first) / 0.5;
    }

    [Fact]
    public async Task A_stopped_move_leaves_a_mount_tracking_at_the_sidereal_rate_tracking()
    {
        var telescope = Connect();
        telescope.Tracking = true;
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        (await Target().StopAxisAsync(Axis.Axis1)).ShouldBeTrue();

        Session.Mount.Layer.Tracking.ShouldBeTrue();
    }

    // A comet or a satellite: the axis turns far faster than the sidereal rate once the move is over.
    [Fact]
    public async Task A_stopped_move_leaves_a_mount_tracking_with_a_large_rate_offset_tracking()
    {
        var telescope = Connect();
        telescope.Tracking = true;
        // 40 seconds of right ascension a second is 0.17 degrees a second.
        Session.Command(layer => layer.RightAscensionRate = 40);
        Speed(Axis.Axis1).ShouldBeGreaterThan(0.1, "the offset is not what this test takes it to be");
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        (await Target().StopAxisAsync(Axis.Axis1)).ShouldBeTrue();

        Session.Mount.Layer.Tracking.ShouldBeTrue("the watchdog took tracking for the move and stopped it");
        Session.Mount.Layer.MoveRate(Axis.Axis1).ShouldBe(0);
    }

    // A busy computer holds the watchdog's thread between a read of the position and its own look at the time. Here
    // the thread is held after the first or the second read until the mount has tracked on 0.1 degrees, five times
    // what the confirmation allows. However long that takes on this computer, the time by the thread's own watch is
    // then out by that much of the axis's travel; the time between the two positions, as the mount measured them, is
    // not.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task A_thread_held_up_beside_a_confirming_read_does_not_turn_fast_tracking_off(int held)
    {
        var telescope = Connect();
        telescope.Tracking = true;
        Session.Command(layer => layer.RightAscensionRate = 40);
        Speed(Axis.Axis1).ShouldBeGreaterThan(0.1, "the offset is not what this test takes it to be");
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);
        var reads = 0;
        var target = new WatchdogTarget(Session, Session.Mount, read: () =>
        {
            var read = Fresh();
            if (++reads == held)
                SessionHarness.Until(
                    () => Math.Abs(Fresh().Axis1.Degrees - read.Axis1.Degrees) > 0.1, "the mount to track on");
            return read;
        });

        (await target.StopAxisAsync(Axis.Axis1)).ShouldBeTrue();

        Session.Mount.Layer.Tracking.ShouldBeTrue("the watchdog took tracking for the move and stopped it");
        Session.Mount.Layer.MoveRate(Axis.Axis1).ShouldBe(0);
        reads.ShouldBe(2, "the first two reads did not confirm the stop");
    }

    // The mount does not answer the second read, and the first position comes again. Nothing is known of the axis
    // since, and at a fast tracking rate an axis that has not turned is not one that tracks: the stop is not taken as
    // confirmed, and is tried again, as it was before the time between the reads was taken from the positions.
    [Fact]
    public async Task A_position_that_comes_again_unread_does_not_confirm_the_stop_of_a_fast_tracking_mount()
    {
        var telescope = Connect();
        telescope.Tracking = true;
        Session.Command(layer => layer.RightAscensionRate = 40);
        Speed(Axis.Axis1).ShouldBeGreaterThan(0.1, "the offset is not what this test takes it to be");
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);
        var reads = 0;
        MountSnapshot? first = null;
        var target = new WatchdogTarget(Session, Session.Mount, read: () => ++reads <= 2 ? first ??= Fresh() : Fresh());

        await target.StopAxisAsync(Axis.Axis1);

        reads.ShouldBeGreaterThan(2, "a position that was not read again confirmed the stop");
    }

    // Near the zenith the azimuth axis of an altazimuth mount turns at many times the sidereal rate to follow a star.
    [Fact]
    public async Task A_stopped_move_leaves_an_altazimuth_mount_near_the_zenith_tracking()
    {
        var telescope = Connect(s => s with
        {
            DriverSettings = new JsonObject { ["mountType"] = "AltAz" },
            // The usual travel ends at 80 degrees of altitude, where the azimuth rate is still small.
            AxisTravel = new AxisTravelSettings(210, -5, 90)
        });
        telescope.AlignmentMode.ShouldBe(AlignmentModes.algAltAz);
        telescope.Tracking = false;
        telescope.SlewToAltAz(10, 89.5);
        telescope.Tracking = true;
        SessionHarness.Until(() => Speed(Axis.Axis1) > 0.1, "the azimuth axis to turn as fast as this test takes it to");
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        (await Target().StopAxisAsync(Axis.Axis1)).ShouldBeTrue();

        Session.Mount.Layer.Tracking.ShouldBeTrue("the watchdog took tracking for the move and stopped it");
        Session.Mount.Layer.MoveRate(Axis.Axis1).ShouldBe(0);
    }
}
