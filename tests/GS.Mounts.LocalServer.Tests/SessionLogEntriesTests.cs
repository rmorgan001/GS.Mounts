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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Api.Contracts;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// What the mount API, the dashboard and its hand control write to the session log, which the Tools site reads
/// to list the mount's activity.
/// </summary>
public sealed class SessionLogEntriesTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public SessionLogEntriesTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountPanel Panel() => new(_h.Slots[1], _h.Settings, new PulseHistory(), null, _h.Monitor);

    private (MonitorDevice Device, MonitorCategory Category, MonitorType Type, string Method, string Message)[] Records =>
        [.. _h.Monitor.Records];

    // What a refused command throws is not what these look at.
    private static void Attempt(Action action)
    {
        try
        {
            action();
        }
        catch (Exception)
        {
            // The entry is written before the command is tried.
        }
    }

    [Fact]
    public void An_API_command_is_an_information_entry_with_the_instance_and_its_arguments()
    {
        _h.Configure(1);
        var api = new MountApi1(_context);
        api.Connect();

        Attempt(() => api.AxisGoTo(1, 12.5));

        Records.ShouldContain(r => r.Device == MonitorDevice.Telescope && r.Category == MonitorCategory.Interface
            && r.Type == MonitorType.Information && r.Method == "AxisGoTo"
            && r.Message == $"Api|{((ComObjectBase)api).InstanceId}|1, 12.5");
    }

    [Fact]
    public void An_API_command_that_is_refused_is_also_a_warning()
    {
        _h.Configure(1, s => s with { ControlMode = ControlMode.AscomOnly });
        var api = new MountApi1(_context);
        api.Connect();

        Should.Throw<Exception>(() => api.AxisSlew(1, 1));

        Records.ShouldContain(r => r.Method == "AxisSlew" && r.Type == MonitorType.Information);
        Records.ShouldContain(r => r.Method == "AxisSlew" && r.Type == MonitorType.Warning
            && r.Message.StartsWith("Api|", StringComparison.Ordinal));
    }

    [Fact]
    public void Reading_through_the_API_is_not_an_information_entry()
    {
        _h.Configure(1);
        var api = new MountApi1(_context);
        api.Connect();
        _ = api.DriverId;

        Records.ShouldNotContain(r => r.Method == "DriverId" && r.Type == MonitorType.Information);
    }

    [Fact]
    public void Dashboard_actions_are_the_entries_GSServer_s_log_tools_look_for()
    {
        _h.Configure(1);
        var panel = Panel();

        Attempt(panel.Connect);
        Attempt(() => panel.SetTracking(true));
        Attempt(() => panel.Slew(new EquatorialCoordinates(5.5, 20)));
        Attempt(panel.Park);
        Attempt(panel.Unpark);
        Attempt(panel.Abort);

        var ui = Records.Where(r => r.Device == MonitorDevice.Ui && r.Category == MonitorCategory.Interface
                                    && r.Type == MonitorType.Information)
            .Select(r => $"{r.Method}|{r.Message}").ToArray();
        ui.ShouldContain("Execute|ClickConnectCommand");
        ui.ShouldContain("Execute|ClickTrackingCommand|True");
        ui.ShouldContain("AcceptRaGoToDialog|to|5.5|20");
        ui.ShouldContain("ClickPark|False");
        ui.ShouldContain("ClickPark|True");
        ui.ShouldContain("Execute|ClickStopCommand");
    }

    [Fact]
    public void The_hand_control_writes_GSServer_s_hand_controller_entries()
    {
        _h.Configure(1);
        var panel = Panel();

        panel.NoteHandMove("Left", 3);
        panel.NoteHandStop(Axis.Axis1);
        panel.NoteHandSpeed(4, faster: true);
        panel.NoteHandMove("NE", 4);
        panel.NoteHandStop(Axis.Axis1);
        panel.NoteHandStop(Axis.Axis2);

        var entries = Records.Select(r => $"{r.Device}|{r.Category}|{r.Method}|{r.Message}").ToArray();
        entries.ShouldBe(
        [
            "Server|Server|set_HcSpeed|3",
            "Ui|Interface|Execute|HcMouseDownLeftCommand",
            "Server|Server|HcMoves|3|Moving|SlewLeft||",
            "Ui|Interface|View|HcMouseUp|Ra",
            "Server|Server|HcMoves|3|Moving|SlewNoneRa||",
            "Ui|Interface|Execute|HcSpeedupCommand",
            "Server|Server|set_HcSpeed|4",
            "Ui|Interface|Execute|HcMouseDownNECommand",
            "Server|Server|HcMoves|4|Moving|SlewNorthEast||",
            "Ui|Interface|View|HcMouseUp|Ra",
            "Server|Server|HcMoves|4|Moving|SlewNoneRa||",
            "Ui|Interface|View|HcMouseUp|Dec",
            "Server|Server|HcMoves|4|Moving|SlewNoneDec||"
        ]);
    }

    [Fact]
    public void A_hand_control_entry_has_the_columns_the_site_reads()
    {
        _h.Configure(1);
        var panel = Panel();

        panel.NoteHandMove("Up", 2);

        // Speed, state, direction and the two axis positions, though the positions are empty with no mount.
        Records.Last(r => r.Method == "HcMoves").Message.Split('|').Length.ShouldBe(5);
    }

    [Fact]
    public void A_saved_change_is_logged_as_the_setting_that_changed_and_nothing_else()
    {
        _h.Configure(1);
        using var changes = new SettingsChangeLog(_h.Settings, _h.Monitor);
        var before = Records.Length;

        _h.Settings.UpdateSlot(1, s => s with { PollIntervalIdleMs = s.PollIntervalIdleMs + 111 });
        _h.Settings.UpdateSlot(1, s => s);

        var added = Records.Skip(before).ToArray();
        added.Length.ShouldBe(1);
        added[0].Device.ShouldBe(MonitorDevice.Server);
        added[0].Category.ShouldBe(MonitorCategory.Server);
        added[0].Type.ShouldBe(MonitorType.Information);
        added[0].Method.ShouldBe("set_PollIntervalIdleMs");
    }
}
