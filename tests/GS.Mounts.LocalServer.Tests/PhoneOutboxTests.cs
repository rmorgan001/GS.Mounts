// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Diagnostics;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Phone;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A clock a test moves.</summary>
internal sealed class ManualTime : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 17, 2, 14, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
    public void Pass(TimeSpan by) => Now += by;
}

/// <summary>A channel that records what it is given.</summary>
internal sealed class FakeSender(ChannelSet channel = ChannelSet.Ntfy) : IAlertSender
{
    private readonly Lock _gate = new();
    private readonly List<OutgoingAlert> _sent = [];

    public ChannelSet Channel => channel;
    public List<string> Cancelled { get; } = [];
    public Func<OutgoingAlert, Task<SendResult>> Answer = _ => Task.FromResult(new SendResult(SendOutcome.Sent));

    public IReadOnlyList<OutgoingAlert> Sent
    {
        get
        {
            lock (_gate) return [.. _sent];
        }
    }

    public Task<SendResult> SendAsync(OutgoingAlert alert, CancellationToken token)
    {
        lock (_gate) _sent.Add(alert);
        return Answer(alert);
    }

    public Func<string, SendResult> Cancels = _ => new SendResult(SendOutcome.Sent);

    public Task<SendResult> CancelAsync(string receipt, CancellationToken token)
    {
        Cancelled.Add(receipt);
        return Task.FromResult(Cancels(receipt));
    }
}

/// <summary>Alerts that fail when a channel alert is raised.</summary>
internal sealed class RefusingAlerts(IAlertService inner) : IAlertService
{
    public Alert Raise(string key, AlertSeverity severity, int? slot, string category, string message,
        string? details = null, bool lasting = true) => throw new InvalidOperationException("no");
    public Alert Note(string key, AlertSeverity severity, int? slot, string category, string message, bool quiet = false) =>
        inner.Note(key, severity, slot, category, message, quiet);
    public void Failed(int? slot, string message) => inner.Failed(slot, message);
    public void FailureRead(int? slot, string message) => inner.FailureRead(slot, message);
    public AlertSeverity? LevelOf(int? slot, string message) => inner.LevelOf(slot, message);
    public void Resolve(string key) => inner.Resolve(key);
    public void Acknowledge(long id) => inner.Acknowledge(id);
    public void AcknowledgeAll(int? slot = null, Func<Alert, bool>? which = null) => inner.AcknowledgeAll(slot, which);
    public void ClearRead(int? slot = null) => inner.ClearRead(slot);
    public void Save() => inner.Save();
    public long LastSaved => inner.LastSaved;
    public IReadOnlyList<Alert> All() => inner.All();
    public event EventHandler? Changed { add { } remove { } }
}

/// <summary>Delivery: joining, retries, holding (docs/specs/phone-alerts.md).</summary>
public sealed class PhoneOutboxTests
{
    private readonly ManualTime _time = new();
    private readonly FakeSender _sender = new();
    private readonly AlertService _alerts = new(new RecordingMonitor());

    private PhoneOutbox Box(FakeSender? sender = null) => new(sender ?? _sender, _alerts, _time);

    private OutgoingAlert Message(
        long id = 1, AlertSeverity severity = AlertSeverity.Error, int slot = 1, AlertGroup group = AlertGroup.LinkLost) =>
        new(PhoneEvent.Raised, group, $"slot{slot}.link", severity, slot, $"GS Mount {slot}",
            $"GS Mount {slot} · {group}", $"message {id}", null, 1, _time.Now.UtcDateTime, _time.Now.UtcDateTime, id);

    private async Task Pass(PhoneOutbox box, TimeSpan by)
    {
        _time.Pass(by);
        await box.PumpAsync();
    }

    private static Task<SendResult> Says(SendOutcome outcome, DateTime? until = null) =>
        Task.FromResult(new SendResult(outcome, "it said no", NotBeforeUtc: until));

    private bool ChannelAlertOpen => _alerts.All().Any(a => a.Key == "server.phone.ntfy" && !a.Resolved);

    private static TimeSpan Seconds(double s) => TimeSpan.FromSeconds(s);

    [Fact]
    public async Task Five_alerts_in_a_second_arrive_as_one()
    {
        var box = Box();
        for (var i = 1; i <= 5; i++)
        {
            box.Post(Message(i, i == 3 ? AlertSeverity.Critical : AlertSeverity.Warning));
            await Pass(box, Seconds(0.2));
        }
        _sender.Sent.ShouldBeEmpty();

        await Pass(box, Seconds(2));

        var one = _sender.Sent.ShouldHaveSingleItem();
        one.Title.ShouldBe("GS Mount 1 · 5 alerts");
        one.Severity.ShouldBe(AlertSeverity.Critical);
        one.Message.ShouldContain("message 1");
        one.Message.ShouldContain("message 5");
    }

    [Fact]
    public async Task A_cleared_joined_with_a_new_alert_is_sent_as_the_new_alert()
    {
        var box = Box();
        box.Post(Message(1) with { Event = PhoneEvent.Cleared });
        box.Post(Message(2));

        await Pass(box, Seconds(3));

        _sender.Sent.ShouldHaveSingleItem().Event.ShouldBe(PhoneEvent.Raised);
    }

    [Fact]
    public async Task Two_mounts_are_not_joined()
    {
        var box = Box();
        box.Post(Message(1, slot: 1));
        box.Post(Message(2, slot: 2));

        await Pass(box, Seconds(3));

        _sender.Sent.Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_webhook_and_emergencies_are_not_joined()
    {
        var webhook = new FakeSender(ChannelSet.Webhook);
        var pushover = new FakeSender(ChannelSet.Pushover);
        var boxes = new[] { Box(webhook), Box(pushover) };
        foreach (var box in boxes)
        {
            box.Post(Message(1, AlertSeverity.Critical));
            box.Post(Message(2, AlertSeverity.Critical));
            await Pass(box, Seconds(3));
        }

        webhook.Sent.Count.ShouldBe(2);
        pushover.Sent.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Server_errors_retry_three_times_then_raise_the_channel_alert()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.Retry);
        box.Post(Message(severity: AlertSeverity.Warning));
        await Pass(box, Seconds(2));
        await Pass(box, Seconds(5));
        await Pass(box, Seconds(30));
        ChannelAlertOpen.ShouldBeFalse();

        await Pass(box, Seconds(120));

        _sender.Sent.Count.ShouldBe(4);
        ChannelAlertOpen.ShouldBeTrue();
        box.Over(1);
        await Pass(box, Seconds(600));
        await Pass(box, Seconds(600));
        _sender.Sent.Count.ShouldBe(5, "a warning that is over is then dropped");
    }

    [Fact]
    public async Task A_critical_is_still_tried_for_an_hour()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.Retry);
        box.Post(Message(severity: AlertSeverity.Critical));
        box.Over(1);
        for (var i = 0; i < 100; i++) await Pass(box, Seconds(120));
        var tried = _sender.Sent.Count;

        await Pass(box, Seconds(600));

        tried.ShouldBeInRange(25, 40);
        _sender.Sent.Count.ShouldBe(tried, "an hour has passed");
    }

    [Fact]
    public async Task A_refused_message_is_not_retried()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.Refused);
        box.Post(Message());

        await Pass(box, Seconds(2));
        await Pass(box, Seconds(600));

        _sender.Sent.Count.ShouldBe(1);
        ChannelAlertOpen.ShouldBeTrue();
        box.Status.LastFailure.ShouldBe("it said no");
    }

    [Fact]
    public async Task A_failure_in_raising_the_channel_alert_does_not_end_the_channel()
    {
        var sender = new FakeSender(ChannelSet.Webhook);
        await using var box = new PhoneOutbox(sender, new RefusingAlerts(_alerts), _time);
        sender.Answer = _ => Says(SendOutcome.Refused);
        box.Start();
        box.Post(Message(1));
        SessionHarness.Until(() => sender.Sent.Count == 1, "the first try");
        sender.Answer = _ => Says(SendOutcome.Sent);

        box.Post(Message(2));

        SessionHarness.Until(() => sender.Sent.Count == 2, "the next message");
    }

    [Fact]
    public async Task A_good_send_resolves_the_channel_alert()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.Refused);
        box.Post(Message(1));
        await Pass(box, Seconds(2));
        _sender.Answer = _ => Says(SendOutcome.Sent);
        box.Post(Message(2));

        await Pass(box, Seconds(2));

        ChannelAlertOpen.ShouldBeFalse();
        box.Status.LastSentUtc.ShouldBe(_time.Now.UtcDateTime);
        box.Status.LastFailure.ShouldBeNull();
    }

    [Fact]
    public async Task A_rate_limit_stops_the_channel_until_its_time()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime.AddHours(1));
        box.Post(Message(1));
        await Pass(box, Seconds(2));
        box.Post(Message(2, slot: 2));
        await Pass(box, TimeSpan.FromMinutes(30));
        _sender.Sent.Count.ShouldBe(1);
        _sender.Answer = _ => Says(SendOutcome.Sent);

        await Pass(box, TimeSpan.FromMinutes(31));

        _sender.Sent.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_rate_limit_that_is_already_over_waits_a_moment_before_the_next_try()
    {
        var box = Box();
        var tries = 0;
        _sender.Answer = _ =>
        {
            // Retry-After: 0, or a reset time that has already passed by this computer's clock.
            if (++tries > 20) return Says(SendOutcome.Sent);
            return Says(SendOutcome.RateLimited, _time.Now.UtcDateTime.AddSeconds(-5));
        };
        box.Post(Message(1));

        await Pass(box, Seconds(2));

        _sender.Sent.Count.ShouldBeLessThan(3, "not a loop of resends");
    }

    [Fact]
    public async Task A_second_emergency_for_one_alert_does_not_orphan_the_first_receipt()
    {
        var receipts = new Queue<string>(["r1", "r2"]);
        var pushover = new FakeSender(ChannelSet.Pushover)
        {
            Answer = _ => Task.FromResult(new SendResult(SendOutcome.Sent, Receipt: receipts.Dequeue()))
        };
        var box = Box(pushover);
        box.Post(Message(7, AlertSeverity.Critical));
        await Pass(box, Seconds(5));
        box.Post(Message(7, AlertSeverity.Critical));
        await Pass(box, Seconds(5));
        pushover.Sent.Count.ShouldBe(2);

        box.Over(7);
        await box.PumpAsync();

        pushover.Cancelled.OrderBy(r => r).ShouldBe(["r1", "r2"]);
    }

    [Fact]
    public async Task A_sender_that_never_answers_does_not_delay_Post()
    {
        _sender.Answer = _ => new TaskCompletionSource<SendResult>().Task;
        await using var box = Box();
        box.Start();

        // Raise is covered where the outbox is subscribed to the alerts: PhoneAlertsTests.
        // The sender never answers, so a Post that waited for it would never be back: the limit is only for that,
        // and is no measure of how quick this computer is.
        await Task.Run(() =>
        {
            for (var i = 0; i < 100; i++) box.Post(Message(i, AlertSeverity.Critical));
        }).WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Old_messages_after_sleep_become_one_summary()
    {
        var box = Box();
        box.Pause();
        box.Post(Message(1, slot: 1));
        box.Post(Message(2, slot: 2));
        await Pass(box, TimeSpan.FromMinutes(20));
        _sender.Sent.ShouldBeEmpty();

        box.Resume();
        await Pass(box, Seconds(2));

        var summary = _sender.Sent.ShouldHaveSingleItem();
        summary.Message.ShouldContain("message 1");
        summary.Message.ShouldContain("message 2");
    }

    [Fact]
    public async Task A_resolved_emergency_is_cancelled()
    {
        var pushover = new FakeSender(ChannelSet.Pushover)
        {
            Answer = _ => Task.FromResult(new SendResult(SendOutcome.Sent, Receipt: "r1"))
        };
        var box = Box(pushover);
        box.Post(Message(7, AlertSeverity.Critical));
        await box.PumpAsync();

        box.Over(7);
        await box.PumpAsync();
        box.Over(7);
        await box.PumpAsync();

        pushover.Cancelled.ShouldBe(["r1"]);
    }

    [Fact]
    public async Task Stop_waits_for_critical_only()
    {
        var box = Box();
        box.Post(Message(1, AlertSeverity.Warning));
        box.Post(Message(2, AlertSeverity.Critical, slot: 2));

        await box.StopAsync(Seconds(3));

        _sender.Sent.ShouldHaveSingleItem().AlertId.ShouldBe(2);
    }

    [Fact]
    public async Task A_full_queue_drops_info_first()
    {
        var webhook = new FakeSender(ChannelSet.Webhook);
        var box = Box(webhook);
        box.Post(Message(1, AlertSeverity.Info));
        for (var i = 2; i <= 501; i++) box.Post(Message(i));

        await box.PumpAsync();

        webhook.Sent.Count.ShouldBe(500);
        webhook.Sent.ShouldNotContain(m => m.AlertId == 1);
    }
}
