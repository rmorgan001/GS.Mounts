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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Model3D;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Which way a Sky-Watcher's declination axis is driven and drawn.</summary>
public sealed class SkyWatcherDeclinationTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly FakeSkyWatcher _mount = new();
    private readonly SlotManager _slots;

    public SkyWatcherDeclinationTests()
    {
        // The basic command set, whose :G says which way an axis is to turn.
        foreach (var axis in new[] { _mount.Axis1, _mount.Axis2 }) (axis.VersionMajor, axis.VersionMinor) = (2, 0x10);
        _slots = new SlotManager(_h.Services with
        {
            Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_mount)]
        });
        _h.Settings.Save(SessionHarness.Simulated(6) with { DriverId = "SkyWatcher" });
        _slots[6].Connect(1);
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    // The direction digit of the last :G sent to the declination axis: 0 forward, 1 backward.
    private char Turned()
    {
        SessionHarness.Until(() => Modes().Count > 0, "a :G");
        return Modes()[^1][4];
    }

    private List<string> Modes()
    {
        lock (_mount.Received) return [.. _mount.Received.Where(c => c.StartsWith(":G2", StringComparison.Ordinal))];
    }

    private IMountPanel Pad() => new SlotDirectory(_slots, _h.Settings).Panel(6);

    // As GSServer's hand control from home: up takes a Sky-Watcher's declination axis backwards.
    [Theory]
    [InlineData(0.5, '1')]
    [InlineData(-0.5, '0')]
    public void The_hand_pad_drives_the_declination_axis_the_way_the_model_shows(double rate, char direction)
    {
        Pad().MoveAxis(Axis.Axis2, rate);

        Turned().ShouldBe(direction);
        Pad().MoveAxis(Axis.Axis2, 0);
    }

    // As GSServer, ASCOM's MoveAxis turns the axis as the mount counts it.
    [Fact]
    public void A_client_s_MoveAxis_goes_to_the_mount_as_it_is_given()
    {
        _slots[6].Mount.Layer.MoveAxis(Axis.Axis2, 0.5);

        Turned().ShouldBe('0');
        _slots[6].Mount.Layer.MoveAxis(Axis.Axis2, 0);
    }

    [Fact]
    public void The_dashboard_is_told_so_that_the_model_is_drawn_that_way()
    {
        Pad().Read().NorthernDeclinationMirrored.ShouldBeTrue();
    }

    // The greyed arrows count the same way as the pad does.
    [Fact]
    public void Past_a_limit_the_declination_move_greyed_is_the_one_that_goes_further()
    {
        _h.Settings.UpdateSlot(6, s => s with { Limits = s.Limits! with { MinimumAltitudeDegrees = 30 } });
        // Low in the sky, with the counterweight down: declination 10, which this mount counts as 170.
        _slots[6].Mount.Layer.ReSyncToPark(new AxisPosition(90, 170));
        SessionHarness.Until(() => Pad().Read().PastLimit != default, "a reading past the limit");

        var past = Pad().Read().PastLimit;

        // Up the pad raises it, back within the limit; down lowers it further.
        (past.Axis2Plus, past.Axis2Minus).ShouldBe((false, true));
        Should.Throw<InvalidOperationException>(() => Pad().MoveAxis(Axis.Axis2, -0.5));
        Pad().MoveAxis(Axis.Axis2, 0.5);
        Pad().MoveAxis(Axis.Axis2, 0);
    }

    // The phone's letters go by the sky. This mount counts its declination backwards, which the pad already allows for.
    [Fact]
    public void A_declination_counted_backwards_does_not_turn_the_phone_s_N_round_a_second_time()
    {
        // Before the pole: declination 10, which this mount counts as 170.
        _slots[6].Mount.Layer.ReSyncToPark(new AxisPosition(90, 170));
        SessionHarness.Until(() => Pad().Read().Snapshot is { } at && Math.Abs(at.Axis2.Degrees - 170) < 0.5,
            "a reading where it stands");

        Pad().Read().Sky.ShouldBe(default);
    }

    [Fact]
    public void A_mirrored_mount_is_drawn_where_it_points()
    {
        var drawing = new Model3DSettings();

        var mirrored = Model3DScene.Pose(
            AlignmentMode.GermanPolar, 28, new AxisPosition(90, 66), PierSide.West, drawing,
            northernDeclinationMirrored: true);

        mirrored.ShouldBe(Model3DScene.Pose(
            AlignmentMode.GermanPolar, 28, new AxisPosition(90, 114), PierSide.West, drawing));
    }
}
