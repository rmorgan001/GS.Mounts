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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by the review of the whole codebase, in what the pages do.</summary>
public sealed class FourthReviewPageTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    // The real panel, with something that can happen elsewhere between two of the page's commands.
    private sealed class Interrupted(IMountPanel inner) : IMountPanel
    {
        public Action? AtWouldFlip { get; set; }
        public Action? AfterSetTracking { get; set; }
        public int Slews { get; private set; }

        public bool WouldFlip(EquatorialCoordinates target)
        {
            AtWouldFlip?.Invoke();
            return inner.WouldFlip(target);
        }

        public void SetTracking(bool on)
        {
            inner.SetTracking(on);
            if (on) AfterSetTracking?.Invoke();
        }

        public void Slew(EquatorialCoordinates target)
        {
            Slews++;
            inner.Slew(target);
        }

        public MountPanelState Read() => inner.Read();
        public void Connect() => inner.Connect();
        public void Disconnect() => inner.Disconnect();
        public void SetTrackingRate(TrackingRate rate) => inner.SetTrackingRate(rate);
        public void Sync(EquatorialCoordinates position) => inner.Sync(position);
        public void MoveAxis(Axis axis, double degreesPerSecond) => inner.MoveAxis(axis, degreesPerSecond);
        public void Abort() => inner.Abort();
        public void EmergencyStop() => inner.EmergencyStop();
        public long Stops => inner.Stops;
        public void ChoosePark(string? name) => inner.ChoosePark(name);
        public void SaveParkPosition(string? previous, ParkPosition park) => inner.SaveParkPosition(previous, park);
        public void DeleteParkPosition(string name) => inner.DeleteParkPosition(name);
        public void Park() => inner.Park();
        public void Unpark() => inner.Unpark();
        public void SetPark() => inner.SetPark();
        public void FindHome() => inner.FindHome();
        public void AutoHome() => inner.AutoHome();
        public void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond) =>
            inner.PulseGuide(direction, milliseconds, degreesPerSecond);
    }

    private (MountDashboardViewModel View, Interrupted Panel) Pointing()
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new System.Text.Json.Nodes.JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 }
        });
        var panel = new Interrupted(Directory.Panel(1));
        var view = new MountDashboardViewModel(panel);
        view.ConnectCommand.Execute(null);
        // Away from the pole, where a spiral has somewhere to go, and with tracking off again.
        _h.Slots[1].Command(layer => layer.Tracking = true);
        _h.Slots[1].Command(layer => layer.SlewToCoordinates(
            new((layer.SiderealTimeHours + 23) % 24, 60)));
        _h.Slots[1].Command(layer => layer.Tracking = false);
        view.Refresh();
        view.ErrorMessage.ShouldBeNull();
        return (view, panel);
    }

    // ---- A spiral search and a stop --------------------------------------------------------------------

    [Theory]
    [InlineData("out")]
    [InlineData("go to")]
    public void A_stop_while_a_spiral_move_is_checked_ends_it(string how)
    {
        var (view, panel) = Pointing();
        if (how == "go to")
        {
            view.SpiralNew();
            _h.Slots[1].Command(layer => layer.Tracking = false);
            view.Refresh();
        }
        panel.AtWouldFlip = () => _h.Slots[1].EmergencyStop();

        if (how == "go to") view.SpiralGoTo(1);
        else view.SpiralOut();

        panel.Slews.ShouldBe(0);
        _h.Slots[1].Mount.Layer.Tracking.ShouldBeFalse();
        _h.Slots[1].Mount.Layer.Slewing.ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull();
    }

    [Fact]
    public void A_stop_as_the_search_turns_tracking_on_leaves_it_off()
    {
        var (view, panel) = Pointing();
        panel.AfterSetTracking = () => _h.Slots[1].EmergencyStop();

        view.SpiralOut();

        panel.Slews.ShouldBe(0);
        _h.Slots[1].Mount.Layer.Tracking.ShouldBeFalse();
    }

    // ---- One click after a stop from elsewhere ---------------------------------------------------------

    private static readonly (Axis Axis, int Sign)[] Up = [(Axis.Axis2, 1)];

    [Theory]
    [InlineData("STOP ALL")]
    [InlineData("fault")]
    public async Task A_one_click_button_goes_out_when_something_else_stops_the_mount(string how)
    {
        var (view, _) = Pointing();
        view.OneClick = true;
        await view.Press(Up);
        view.Refresh();
        view.IsLatched(Up).ShouldBeTrue();

        if (how == "STOP ALL") Directory.StopAll();
        else _h.Slots[1].Mount.Layer.ReportFault("a limit was passed");
        SessionHarness.Until(() =>
        {
            view.Refresh();
            return !view.IsLatched(Up);
        }, "the button to go out");

        await view.Press(Up);
        view.Refresh();
        view.IsLatched(Up).ShouldBeTrue();
        _h.Slots[1].Mount.Layer.Slewing.ShouldBeTrue();
    }

    // ---- The pulse chart -------------------------------------------------------------------------------

    private static PulseEntry Pulse(int requested, double actual, bool rejected = false) =>
        new(1, Axis.Axis1, DateTime.UtcNow, requested, actual, 0.002, rejected);

    [Fact]
    public void A_rejected_pulse_does_not_set_the_chart_s_scale()
    {
        PulseEntry[] pulses = [Pulse(100, 103), Pulse(1000, 0, rejected: true), Pulse(100, 95)];

        var scale = PulseScale.Of(pulses);

        scale.ShouldBe(5);
        PulseScale.Height(pulses[0], scale).ShouldBe(3.0 / 5 * 48, 1e-9);
        // Its bar fills the chart and goes no further.
        PulseScale.Height(pulses[1], scale).ShouldBe(48);
    }

    [Fact]
    public void An_empty_or_exact_history_still_has_a_scale() =>
        PulseScale.Of([Pulse(100, 100)]).ShouldBe(2);

    // ---- Traffic only ----------------------------------------------------------------------------------

    [Fact]
    public void Traffic_only_keeps_the_replies_that_failed()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gsm-traffic-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var monitor = new MountMonitor(folder, _h.Clock, new MonitorSettings
            {
                Devices = [.. Enum.GetValues<MonitorDevice>()], Categories = [.. Enum.GetValues<MonitorCategory>()],
                Types = [.. Enum.GetValues<MonitorType>()], StartMonitor = true
            });
            monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Data, 1, "sent", "Sent");
            monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Warning, 1, "failed", "Completed");
            monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Warning, 1, "late", "LateReply");
            monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Error, 1, "gone", "ReopenFailed");
            monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Warning, 1, "other", "Log");
            SessionHarness.Until(() => monitor.Recent().Count == 5, "the entries");
            var view = new LogsViewModel(new LogSource(monitor, folder)) { TrafficOnly = true };

            view.Refresh();

            view.Entries.Select(e => e.Message).ShouldBe(["gone", "late", "failed", "sent"]);
        }
        finally
        {
            if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, recursive: true);
        }
    }
}
