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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What becomes a notice besides the alerts (docs/specs/notices.md).</summary>
public sealed class NoticeSourceTests : IDisposable
{
    private sealed class Events : ISystemEvents
    {
        public event EventHandler<string>? Ending;
        public event EventHandler? Suspending;
        public event EventHandler? Resumed;
        public void End(string why) => Ending?.Invoke(this, why);
        public void Sleep() => Suspending?.Invoke(this, EventArgs.Empty);
        public void Wake() => Resumed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Broken : ISpeech
    {
        public IReadOnlyList<string> Voices() => [];
        public void Say(string text, string voice, int volume) => throw new InvalidOperationException("no speakers");
        public void SayUrgent(string text, string voice, int volume) => Say(text, voice, volume);
    }

    private readonly SessionHarness _h = new();
    private readonly AlertService _alerts;
    private readonly SlotManager _slots;

    public NoticeSourceTests()
    {
        _alerts = new AlertService(_h.Monitor);
        _slots = new SlotManager(_h.Services with { Alerts = _alerts });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _alerts.Dispose();
        _h.Dispose();
    }

    private Alert Notice(string key)
    {
        SessionHarness.Until(() => _alerts.All().Any(a => a.Key == key), key);
        return _alerts.All().Single(a => a.Key == key);
    }

    private void Save(Func<SlotSettings, SlotSettings> change)
    {
        _h.Settings.UpdateSlot(1, change);
        _slots[1].ApplySettings();
    }

    [Fact]
    public void A_connected_mount_left_without_a_site_is_noted()
    {
        _slots[1].Connect(MountPanel.Client);

        Save(s => s with { Site = null });

        var notice = Notice("slot1.site.none");
        (notice.Severity, notice.Slot, notice.Category, notice.Lasting).ShouldBe(
            (AlertSeverity.Warning, 1, "Settings", false));
        notice.Message.ShouldBe("There is no site; the mount keeps the one it has, with the other settings");
    }

    [Fact]
    public void A_new_site_in_the_other_hemisphere_is_noted()
    {
        _slots[1].Connect(MountPanel.Client);

        Save(s => s with { Site = new ObservingSite(-33, 151, 0) });

        var notice = Notice("slot1.site.hemisphere");
        (notice.Severity, notice.Slot).ShouldBe((AlertSeverity.Warning, 1));
        notice.Message.ShouldBe("The new site is in the other hemisphere and applies when the mount next connects");
    }

    [Fact]
    public void A_voice_failure_is_noted()
    {
        _h.Configure(2, s => s with { Voice = true });
        var voice = new VoiceAnnouncer(_h.Settings, new Broken(), _h.Monitor, alerts: _alerts);

        voice.Say(2, MountAnnouncement.Error);

        var notice = Notice("voice.2");
        (notice.Severity, notice.Slot, notice.Category, notice.Message)
            .ShouldBe((AlertSeverity.Warning, 2, "Voice", "Voice: no speakers"));
    }

    [Fact]
    public void Waking_and_reconnecting_are_noted_as_information()
    {
        var events = new Events();
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        using var safety = new SafetyHandlers(events, _slots, lifetime, _h.Monitor, _alerts);
        _slots[1].Connect(MountPanel.Client);

        events.Sleep();
        events.Wake();

        var woke = Notice("server.woke");
        (woke.Severity, woke.Slot, woke.Category).ShouldBe((AlertSeverity.Info, null, "Safety"));
        woke.Message.ShouldBe("The computer has woken; reconnecting. Tracking stays off until asked for");
        var back = Notice("slot1.woke");
        (back.Severity, back.Slot, back.Category, back.Message)
            .ShouldBe((AlertSeverity.Info, 1, "Link", "GS Mount 1 reconnected after sleep"));
    }

    private MountPanel AutoHomePanel() => new(_slots[1], _h.Settings, new PulseHistory(), monitor: _h.Monitor);

    private void Ended(MountPanel panel) => SessionHarness.Until(
        () => panel.Read() is { AutoHomeProgress: null, Snapshot.Slew: SlewState.None }, "the auto home ending", 60);

    [Fact]
    [Trait("Category", "Slow")]
    public void A_finished_auto_home_is_noted_and_unread_again_the_next_time()
    {
        _slots[1].Connect(MountPanel.Client);
        var panel = AutoHomePanel();

        panel.AutoHome();

        // The search takes longer than most things waited for.
        SessionHarness.Until(() => _alerts.All().Any(a => a.Key == "slot1.autohome"), "the first notice", 60);
        var done = Notice("slot1.autohome");
        (done.Severity, done.Slot, done.Category, done.Message, done.Unread)
            .ShouldBe((AlertSeverity.Info, 1, "Mount", "GS Mount 1 auto home finished", true));
        Ended(panel);
        _alerts.Acknowledge(done.Id);

        panel.AutoHome();

        SessionHarness.Until(() => _alerts.All().Any(a => a.Key == "slot1.autohome" && a.Unread),
            "the second notice", 60);
    }

    [Fact]
    public void A_stopped_auto_home_is_not_noted_as_finished()
    {
        _slots[1].Connect(MountPanel.Client);
        var panel = AutoHomePanel();

        panel.AutoHome();
        panel.Abort();
        Ended(panel);

        _alerts.All().ShouldNotContain(a => a.Key == "slot1.autohome");
    }

    private static MonitorEntry Warning(string method, string message) => new(
        DateTime.UtcNow, 0, 1, 0, MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, 1, method,
        message);

    [Fact]
    public void Dropped_log_entries_are_noted_and_other_logged_warnings_are_not()
    {
        _alerts.LogError(Warning("Voice", "only a warning"));
        _alerts.LogError(Warning("MountMonitor", "12 monitor entries were dropped"));

        var notice = _alerts.All().ShouldHaveSingleItem();
        (notice.Severity, notice.Slot, notice.Category, notice.Message)
            .ShouldBe((AlertSeverity.Warning, null, "Log", "12 monitor entries were dropped"));
    }
}
