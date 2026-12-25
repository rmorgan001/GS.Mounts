// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Collections.Concurrent;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Phone;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Phone alerts joined to the server (docs/specs/phone-alerts.md).</summary>
public sealed class PhoneAlertsTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly AlertService _alerts;
    private readonly PhoneAlertSettings _settings = new()
    {
        On = true, Ntfy = new NtfyChannel(true, Topic: "t"), Pushover = new PushoverChannel(true),
        Webhook = new WebhookChannel { On = true }
    };

    public PhoneAlertsTests() => _alerts = new AlertService(_h.Monitor);

    public void Dispose()
    {
        _alerts.Dispose();
        _h.Dispose();
    }

    private PhoneAlerts Phone(FakeSender sender, ISystemEvents? events = null) => new(
        _alerts, new PhoneRules(() => _settings, _ => true, g => g.ToString(), 0), [sender], TimeProvider.System,
        events);

    private sealed class Events : ISystemEvents
    {
        public event EventHandler<string>? Ending;
        public event EventHandler? Suspending;
        public event EventHandler? Resumed;
        public void End(string why) => Ending?.Invoke(this, why);
        public void Sleep() => Suspending?.Invoke(this, EventArgs.Empty);
        public void Wake() => Resumed?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public void A_raised_alert_reaches_the_sender()
    {
        var sender = new FakeSender(ChannelSet.Webhook);
        using var phone = Phone(sender);

        _alerts.Raise(AlertCatalog.Link(1), AlertSeverity.Error, 1, "Link", "Lost");

        SessionHarness.Until(() => sender.Sent.Count == 1, "the message");
        sender.Sent[0].Key.ShouldBe("slot1.link");
    }

    [Fact]
    public void A_crash_is_sent_before_the_process_ends()
    {
        var sender = new FakeSender(ChannelSet.Ntfy);
        var events = new Events();
        using var phone = Phone(sender);
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        using var safety = new SafetyHandlers(
            events, _h.Slots, lifetime, _h.Monitor, _alerts, alert => phone.SendNow(alert, TimeSpan.FromSeconds(3)));

        events.End("unhandled exception");

        sender.Sent.ShouldContain(m => m.Key == AlertCatalog.EmergencyStop && m.Severity == AlertSeverity.Critical);
    }

    [Fact]
    public async Task A_park_notes_park_done()
    {
        using var slots = new SlotManager(_h.Services with { Alerts = _alerts });
        slots[1].Connect(MountPanel.Client);

        await slots[1].Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(60));

        SessionHarness.Until(() => _alerts.All().Any(a => a.Key == "slot1.park.done"), "the park", 60);
        var done = _alerts.All().Single(a => a.Key == "slot1.park.done");
        (done.Severity, done.Quiet, done.Slot).ShouldBe((AlertSeverity.Info, true, 1));
        done.Message.ShouldStartWith("Parked at ");
    }

    [Fact]
    public async Task Raising_alerts_does_not_wait_for_a_stuck_sender()
    {
        var sender = new FakeSender(ChannelSet.Webhook) { Answer = _ => new TaskCompletionSource<SendResult>().Task };
        var phone = Phone(sender);

        // The sender never answers, so whatever waited for it would never be back: the limits are only for that, and
        // are no measure of how quick this computer is.
        await Task.Run(() =>
        {
            for (var i = 0; i < 50; i++)
                _alerts.Raise(AlertCatalog.Fault(1, "Limit"), AlertSeverity.Critical, 1, "Mount", "Limit");
        }).WaitAsync(TimeSpan.FromSeconds(30));
        SessionHarness.Until(() => sender.Sent.Count > 0, "a try");
        await Task.Run(phone.Dispose).WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void Nothing_is_sent_while_the_computer_sleeps()
    {
        // Pushover gives an emergency a receipt, and the receipt is cancelled when its alert is over: asleep or not, at
        // the start of a look at what is due, before anything is sent. So a cancel that is seen is a look that has
        // begun.
        var cancelled = new ConcurrentQueue<string>();
        var sender = new FakeSender(ChannelSet.Pushover)
        {
            Answer = a => Task.FromResult(new SendResult(SendOutcome.Sent, Receipt: a.Key)),
            Cancels = receipt =>
            {
                cancelled.Enqueue(receipt);
                return new SendResult(SendOutcome.Sent);
            }
        };
        var events = new Events();
        using var phone = Phone(sender, events);
        int[] marks = [2, 3, 4];
        foreach (var mark in marks)
            _alerts.Raise(AlertCatalog.Link(mark), AlertSeverity.Critical, mark, "Link", "Lost");
        SessionHarness.Until(() => sender.Sent.Count == marks.Length, "the emergencies");

        events.Sleep();
        _alerts.Raise(AlertCatalog.Link(1), AlertSeverity.Critical, 1, "Link", "Lost");
        // No wait of any length shows that nothing is sent, so three looks are followed instead, each begun after the
        // one before was seen. The alert is in the queue with the first cancel or straight after it, and so before the
        // second look begins. That look is over when the third begins: a queue that was not asleep would have sent the
        // alert in it.
        foreach (var mark in marks)
        {
            _alerts.Resolve(AlertCatalog.Link(mark));
            SessionHarness.Until(() => cancelled.Contains(AlertCatalog.Link(mark)), $"the cancel for mount {mark}");
        }
        sender.Sent.ShouldNotContain(m => m.Key == AlertCatalog.Link(1));

        events.Wake();

        SessionHarness.Until(() => sender.Sent.Any(m => m.Key == AlertCatalog.Link(1)), "the message");
    }
}
