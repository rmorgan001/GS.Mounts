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
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountSession Session => _h.Session(1);

    private Telescope1 Connect(Func<SlotSettings, SlotSettings>? change = null)
    {
        _h.Configure(1, s => (change?.Invoke(s) ?? s) with
        {
            Watchdog = new WatchdogSettings { On = true, MoveAxisTimeoutSeconds = 120 }
        });
        var telescope = new Telescope1(_context) { Connected = true };
        if (telescope.AtPark) telescope.Unpark();
        return telescope;
    }

    private WatchdogTarget Target() => new(Session, Session.Mount);

    // How fast the axis turns now, by two reads.
    private double Speed(Axis axis)
    {
        double At()
        {
            Session.Mount.State.Refresh();
            var read = Session.Mount.State.Read();
            return axis == Axis.Axis1 ? read.Axis1.Degrees : read.Axis2.Degrees;
        }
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
        Thread.Sleep(1000);
        Speed(Axis.Axis1).ShouldBeGreaterThan(0.1, "the azimuth rate is not what this test takes it to be");
        telescope.MoveAxis(TelescopeAxes.axisPrimary, 1.0);

        (await Target().StopAxisAsync(Axis.Axis1)).ShouldBeTrue();

        Session.Mount.Layer.Tracking.ShouldBeTrue("the watchdog took tracking for the move and stopped it");
        Session.Mount.Layer.MoveRate(Axis.Axis1).ShouldBe(0);
    }
}
