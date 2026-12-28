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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the pages change, besides the mount, is on the session log as device Ui, category Interface, type Information.</summary>
public sealed class UiActionLogTests : IDisposable
{
    private sealed class Recorder : IMonitor
    {
        public List<(MonitorDevice Device, MonitorCategory Category, MonitorType Type, int Slot, string Message, string Method)> Lines { get; } = [];
        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) =>
            type != MonitorType.Data || Collect;
        public bool Collect { get; set; }
        /// <summary>Told of each message as it is logged, so that how things stood then can be looked at.</summary>
        public Action<string>? Noted { get; set; }
        void IMonitor.Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            string method)
        {
            Lines.Add((device, category, type, slot, message, method));
            Noted?.Invoke(message);
        }
        public void Pulse(PulseEntry pulse) { }
        public IEnumerable<string> Messages => Lines.Select(l => l.Message);
    }

    private readonly SessionHarness _h = new();
    private readonly Recorder _log = new();
    private readonly DpapiSecretStore _secrets = new(null);

    public void Dispose() => _h.Dispose();

    [Fact]
    public void A_slot_save_logs_the_names_of_what_changed_and_never_the_values()
    {
        var setup = new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers, monitor: _log);

        setup.Save(1, s => s with { Polar = s.Polar with { PoleClock = s.Polar.PoleClock with { Convention = ReticleConvention.DirectSkyView } } });

        var line = _log.Lines.ShouldHaveSingleItem();
        (line.Device, line.Category, line.Type, line.Slot).ShouldBe((MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Information, 1));
        line.Message.ShouldBe("SaveSlotSettings|Polar");
        line.Method.ShouldBe("Execute");
    }

    [Fact]
    public void A_slot_save_that_changes_nothing_logs_nothing()
    {
        new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers, monitor: _log).Save(1, s => s);

        _log.Lines.ShouldBeEmpty();
    }

    [Fact]
    public void A_refused_slot_save_logs_nothing()
    {
        var setup = new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers, monitor: _log);

        Should.Throw<Exception>(() => setup.Save(1, _ => throw new SettingsException("no")));

        _log.Lines.ShouldBeEmpty();
    }

    [Fact]
    public void Stop_all_is_logged_before_it_stops()
    {
        _h.Slots[1].Connect(1);
        _h.Slots[1].Command(layer => layer.Tracking = true);
        var trackingWhenLogged = new List<bool>();
        _log.Noted = message =>
        {
            if (message == "StopAllMounts") trackingWhenLogged.Add(_h.Slots[1].Mount.Layer.Tracking);
        };

        new SlotDirectory(_h.Slots, _h.Settings, monitor: _log).StopAll();

        // Logged once, while the mount was still tracking; the stop, which ends that, came after.
        trackingWhenLogged.ShouldBe([true]);
        _h.Slots[1].Mount.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void A_server_save_names_what_changed_and_the_pin_is_only_said_to_be_set()
    {
        var access = new AccessPin(_secrets, TimeProvider.System);
        var setup = new ServerSetup(_h.Settings, _h.Clock, 5050, pin: access, secrets: _secrets, monitor: _log);

        setup.Save(setup.Get() with { Language = "de-DE" });
        setup.SetPin("739");
        setup.SetCertificatePassword("hunter2-secret");

        _log.Messages.ShouldBe(["SaveServerSettings|Language", "SetPin|set", "SetCertificatePassword|set"]);
        _log.Messages.ShouldNotContain(m => m.Contains("739") || m.Contains("hunter2"));
    }

    [Fact]
    public void Phone_alert_secrets_are_named_but_never_logged()
    {
        var setup = new PhoneSetup(_h.Settings, _secrets, [], _ => new PhoneStatus(null, null), _log);

        setup.Save(setup.Get() with { On = true, Ntfy = setup.Get().Ntfy with { On = true, Topic = "my-private-topic" } },
            new Dictionary<string, string?>());

        var line = _log.Messages.ShouldHaveSingleItem();
        line.ShouldStartWith("SavePhoneAlerts|");
        line.ShouldNotContain("my-private-topic");
    }

    [Fact]
    public async Task Browser_connections_are_data_and_only_collected_while_the_monitor_wants_them()
    {
        var circuits = new CircuitTracker(_h.Clock, _log);

        circuits.Opened();
        await circuits.OnConnectionUpAsync(null!, default);
        _log.Lines.ShouldBeEmpty("Data is not gathered unless the monitor is running");

        _log.Collect = true;
        await circuits.OnConnectionUpAsync(null!, default);
        await circuits.OnConnectionDownAsync(null!, default);

        _log.Lines.Select(l => (l.Device, l.Category, l.Type)).Distinct()
            .ShouldBe([(MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Data)]);
        _log.Messages.ShouldBe(["BrowserConnected|3", "BrowserDisconnected|2"]);
    }

    [Fact]
    public void A_view_note_is_data_for_the_slot_and_only_collected_while_the_monitor_wants_it()
    {
        var panel = new SlotDirectory(_h.Slots, _h.Settings, monitor: _log).Panel(1);

        panel.NoteView("PolarOverlay", "opened");
        _log.Lines.ShouldBeEmpty();

        _log.Collect = true;
        panel.NoteView("PolarOverlay", "opened");

        var line = _log.Lines.ShouldHaveSingleItem();
        (line.Device, line.Category, line.Type, line.Slot, line.Message)
            .ShouldBe((MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Data, 1, "PolarOverlay|opened"));
    }

    [Fact]
    public void Changed_compares_lists_by_what_they_hold()
    {
        UiLog.Changed(new Pair([1, 2], "a"), new Pair([1, 2], "a")).ShouldBe("");
        UiLog.Changed(new Pair([1, 2], "a"), new Pair([1, 3], "b")).ShouldBe("Numbers,Word");
    }

    // A list read from the settings file and the same list built by a page are not lists of one kind. Saving the
    // server's settings with nothing altered was logged as a change of the webhook for it.
    [Fact]
    public void Changed_compares_lists_of_different_kinds_by_what_they_hold()
    {
        UiLog.Changed(new Pair(new[] { 1, 2 }, "a"), new Pair(new List<int> { 1, 2 }, "a")).ShouldBe("");
        UiLog.Changed(new Pair(new[] { 1, 2 }, "a"), new Pair(new List<int> { 1, 3 }, "a")).ShouldBe("Numbers");
        UiLog.Changed(new Holder(new Pair(Array.Empty<int>(), "a")), new Holder(new Pair(new List<int>(), "a")))
            .ShouldBe("");
    }

    private sealed record Pair(IReadOnlyList<int> Numbers, string Word);

    private sealed record Holder(Pair Held);
}
