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
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Api.Contracts;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;
using AscomInvalidOperation = ASCOM.InvalidOperationException;
using AscomNotConnected = ASCOM.NotConnectedException;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The per-slot mount API (spec section 12).</summary>
public sealed class MountApiTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public MountApiTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private IMountApi Connected(Func<SlotSettings, SlotSettings>? settings = null)
    {
        if (settings is not null) _h.Configure(1, settings);
        var api = new MountApi1(_context);
        api.Connect();
        return api;
    }

    private static void Wait(Func<bool> condition, string what) => SessionHarness.Until(condition, what, 30);

    [Fact]
    public void Six_API_classes_are_served_but_not_listed_in_the_Chooser()
    {
        var served = ComClasses.All.Where(c => !c.IsTelescope).ToArray();

        served.Select(c => c.ProgId).ShouldBe(Enumerable.Range(1, 6).Select(n => $"GS.Mount{n}.MountApi"));
        served.Select(c => c.Slot).ShouldBe([1, 2, 3, 4, 5, 6]);
        ComClasses.All.Select(c => c.Type.GUID).Distinct().Count().ShouldBe(12);
        foreach (var item in served) ((IMountApi)item.Create(_context)).Slot.ShouldBe(item.Slot);
    }

    [Fact]
    public void Slot_facts_can_be_read_without_connecting()
    {
        _h.Configure(1, s => s with { DisplayName = "Bench", ControlMode = ControlMode.AscomOnly });
        IMountApi api = new MountApi1(_context);

        api.Slot.ShouldBe(1);
        api.DriverId.ShouldBe("Simulator");
        api.DisplayName.ShouldBe("Bench");
        api.ControlMode.ShouldBe("AscomOnly");
        api.IsConnected.ShouldBeFalse();
        Should.Throw<AscomNotConnected>(() => api.GetAxisPosition(1));
        Should.Throw<AscomNotConnected>(() => _ = api.Capabilities);
    }

    [Fact]
    public void Shares_the_slot_with_ASCOM_clients()
    {
        var api = Connected();
        ITelescopeV4 telescope = new Telescope1(_context);
        telescope.Connected = true;

        api.Disconnect();

        api.IsConnected.ShouldBeFalse();
        telescope.Connected.ShouldBeTrue();
        _lifetime.Objects.ShouldBe(2);
        GC.KeepAlive(api);
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void Reports_capabilities_positions_and_state()
    {
        var api = Connected();

        api.Capabilities.CanPark.ShouldBeTrue();
        api.Capabilities.HasHomeSensor.ShouldBeTrue();
        api.Capabilities.AlignmentMode.ShouldBe(2);
        api.GetAxisPosition(1).ShouldBe(90, 1e-4);
        api.GetAxisSteps(2).ShouldBe(3_240_000);
        var positions = api.GetPositionsAndTime();
        positions.Axis2Degrees.ShouldBe(90, 1e-4);
        // The time of the reading and not, say, of the server's start or in local time. The reading may be as old as
        // the last poll, which a busy computer can be seconds late with.
        Math.Abs((positions.SampleUtc - DateTime.UtcNow).TotalSeconds).ShouldBeLessThan(60);
        var state = api.GetSnapshot();
        state.AtHome.ShouldBeTrue();
        state.Declination.ShouldBe(90, 1e-4);
        state.LinkState.ShouldBe("Connected");
        state.FaultMessage.ShouldBe("");
        state.Axis1Steps.ShouldBe(3_240_000);
        api.GetLastFault().ShouldBe("");
        api.GetLinkStatistics().Normal.AverageRoundTripMs.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Moves_axes()
    {
        var api = Connected();

        api.AxisSlew(2, -1);
        api.GetSnapshot().Slewing.ShouldBeTrue();
        // At least so long: longer only moves the axis further from where it began.
        Thread.Sleep(300);
        api.AxisStop(2);
        api.GetSnapshot().Slewing.ShouldBeFalse();
        api.GetAxisPosition(2).ShouldBeLessThan(89.9);

        api.AxisGoTo(2, 88);
        Wait(() => !api.GetSnapshot().Slewing, "the move");
        api.GetAxisPosition(2).ShouldBe(88, 0.01);

        api.AxisMoveSteps(2, 36_000); // one degree
        Wait(() => !api.GetSnapshot().Slewing, "the steps");
        api.GetAxisPosition(2).ShouldBe(89, 0.01);

        // 0.2 degrees, if the pulse is ended on time: a busy computer can be late with that by any length of time, so a
        // pulse that ran long is given again. A wrong rate or length is wrong every time, and none is ever short.
        var moved = 0.0;
        for (var go = 1; go <= 10 && Math.Abs(moved - 0.2) > 0.03; go++)
        {
            var from = api.GetAxisPosition(2);
            api.AxisPulse(2, -0.5, 400);
            Wait(() => !api.GetSnapshot().IsPulseGuiding, "the pulse");
            moved = from - api.GetAxisPosition(2);
            moved.ShouldBeGreaterThan(0.17);
        }

        moved.ShouldBe(0.2, 0.03, "every pulse of ten ran long");
        api.AxisStopInstant(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Axes_are_numbered_one_and_two(int axis)
    {
        var api = Connected();

        Should.Throw<InvalidValueException>(() => api.GetAxisPosition(axis));
        Should.Throw<InvalidValueException>(() => api.AxisSlew(axis, 1));
    }

    [Fact]
    public void Limits_apply_to_API_moves()
    {
        var api = Connected();

        Should.Throw<InvalidValueException>(() => api.AxisGoTo(1, -60));
        Should.Throw<InvalidValueException>(() => api.AxisSlew(1, 100));
    }

    [Fact]
    public void Raw_commands_are_off_unless_the_slot_allows_them()
    {
        var api = Connected();

        Should.Throw<AscomInvalidOperation>(() => api.SendRaw("mountname\r", 0, "\r")).Message.ShouldContain("Raw");
    }

    [Fact]
    public void A_raw_command_goes_to_the_mount_and_is_logged()
    {
        var api = Connected(s => s with { AllowRawCommands = true });

        api.SendRaw("mountname\r", 0, "\r").ShouldBe("=SimScope");
        api.SendRaw("mountversion\r", 5, "\r").ShouldBe("=0100");

        Should.Throw<DriverException>(() => api.SendRaw("mountversion\r", 3, "\r"));
        Should.Throw<InvalidValueException>(() => api.SendRaw("x", 0, ""));
        _h.Monitor.Entries.ShouldContain(e =>
            e.Type == MonitorType.Information && e.Message.Contains("Raw") && e.Message.Contains("mountname"));
    }

    [Fact]
    public void Under_ASCOM_only_the_API_reads_and_stops()
    {
        var api = Connected(s => s with { ControlMode = ControlMode.AscomOnly, AllowRawCommands = true });

        Action[] refused =
        [
            () => api.AxisSlew(1, 1), () => api.AxisGoTo(2, 80), () => api.AxisMoveSteps(2, 1),
            () => api.AxisPulse(2, 0.1, 100), () => api.SendRaw("mountname\r", 0, "\r"), () => _ = api.Extension
        ];
        foreach (var action in refused) Should.Throw<AscomInvalidOperation>(action).Message.ShouldContain("read-only");
        api.GetAxisPosition(1).ShouldBe(90, 1e-4);
        api.AxisStop(1);
    }

    // Where the guard acts: counterweight up at 18 degrees west, and a target at 19 with the limit at 20.
    [Fact]
    public void The_Mount_API_gives_the_same_preview_and_is_a_read()
    {
        var api = Connected(s => s with { ControlMode = ControlMode.AscomOnly });
        var layer = _h.Session().Mount.Layer;
        layer.Tracking = true;
        var geometry = new AxisGeometry(layer.Options.Geometry);
        layer.ReSyncToPark(geometry.Alternate(geometry.PrimaryFromHourAngle(18.0 / 15, 40)));
        var target = new EquatorialCoordinates(Angles.Normalize24(layer.SiderealTimeHours - 19.0 / 15), 40);

        var side = api.GetGotoSide(target.RightAscensionHours, target.DeclinationDegrees);
        var refused = api.GetGotoSide(25, 40);

        (side.Side, side.Reason, side.Guarded, side.Problem).ShouldBe(
            ((int)layer.PreviewSlew(target).Side, "Guard", true, ""));
        side.Side.ShouldNotBe((int)layer.SideOfPier);
        (refused.Side, refused.Reason, refused.Guarded, refused.Problem).ShouldBe(
            (-1, "", false, layer.SlewProblem(new EquatorialCoordinates(25, 40))));
        layer.Slewing.ShouldBeFalse();
        // A fork makes no choice between sides.
        new ApiGotoSide(layer.PreviewSlew(target), german: false).Reason.ShouldBe("");
        // While the computer sleeps, in the words that a slew is refused with.
        _h.Session().Suspend();
        api.GetGotoSide(target.RightAscensionHours, target.DeclinationDegrees).Problem.ShouldBe(
            Should.Throw<MountSuspendedException>(_h.Session().RequireNotHeld).Message);
        // Asked as often as a program likes, it does not fill the log.
        _h.Monitor.Records.ShouldNotContain(record =>
            record.Method == nameof(IMountApi.GetGotoSide) && record.Type == MonitorType.Information);
    }

    [Fact]
    public void Under_API_control_the_API_may_move()
    {
        var api = Connected(s => s with { ControlMode = ControlMode.ApiExclusive });

        api.AxisSlew(2, -0.1);

        api.GetSnapshot().Slewing.ShouldBeTrue();
    }

    [Fact]
    public void The_simulator_extension_changes_the_running_mount()
    {
        var api = Connected();
        var simulator = (ISimulatorApi)api.Extension;

        simulator.MaximumRate.ShouldBe(4);
        simulator.MaximumRate = 0.5;
        simulator.LatencyMilliseconds = 30;
        api.AxisSlew(2, -4);

        // A rate comes from two samples a moment apart, so a busy computer can put one reading out.
        Wait(() => Math.Abs(api.GetSnapshot().Axis2Rate - -0.5) <= 0.05, "axis 2 to move at the new maximum rate");
        api.GetLinkStatistics().Normal.MaximumRoundTripMs.ShouldBeGreaterThan(25);
        Should.Throw<ArgumentOutOfRangeException>(() => simulator.LatePercent = 101);
        Should.Throw<ArgumentOutOfRangeException>(() => simulator.LatencyMilliseconds = -1);
        Should.Throw<ArgumentOutOfRangeException>(() => simulator.MaximumRate = 0);
    }
}
