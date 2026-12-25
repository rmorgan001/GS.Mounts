// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Phone;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the review of phone alerts found (docs/reviews/spec-review-priority.md).</summary>
public sealed class PhoneReviewTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ManualTime _time = new();
    private readonly FakeSender _sender = new();
    private readonly FakeSender _pushover = new(ChannelSet.Pushover);
    private readonly FakeSender _webhook = new(ChannelSet.Webhook);
    private readonly AlertService _alerts = new(new RecordingMonitor());
    private readonly DpapiSecretStore _secrets = new(null);

    public void Dispose() => _h.Dispose();

    private PhoneOutbox Box(FakeSender? sender = null) => new(sender ?? _sender, _alerts, _time);

    private OutgoingAlert Message(
        long id = 1, AlertSeverity severity = AlertSeverity.Error, PhoneEvent what = PhoneEvent.Raised,
        AlertGroup group = AlertGroup.LinkLost) =>
        new(what, group, "slot1.link", severity, 1, "GS Mount 1", $"GS Mount 1 · {group}", $"message {id}", null, 1,
            _time.Now.UtcDateTime, _time.Now.UtcDateTime, id);

    private async Task Pass(PhoneOutbox box, TimeSpan by)
    {
        _time.Pass(by);
        await box.PumpAsync();
    }

    // A time long enough for every quick try and more, taken in steps so that each falls due.
    private async Task Minutes(PhoneOutbox box, int minutes)
    {
        for (var i = 0; i < minutes; i++) await Pass(box, TimeSpan.FromMinutes(1));
    }

    private static Task<SendResult> Says(SendOutcome outcome, DateTime? until = null) =>
        Task.FromResult(new SendResult(outcome, "it said no", NotBeforeUtc: until));

    private void Down(FakeSender? sender = null) => (sender ?? _sender).Answer = _ => Says(SendOutcome.Retry);

    private List<OutgoingAlert> Up(FakeSender? sender = null)
    {
        var delivered = new List<OutgoingAlert>();
        (sender ?? _sender).Answer = a =>
        {
            delivered.Add(a);
            return Says(SendOutcome.Sent);
        };
        return delivered;
    }

    // ---- The queue ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(AlertSeverity.Warning, 10)]
    [InlineData(AlertSeverity.Critical, 90)]
    public async Task An_open_alert_is_still_sent_after_a_long_outage(AlertSeverity severity, int minutes)
    {
        var box = Box();
        Down();
        box.Post(Message(severity: severity));
        await Minutes(box, minutes);
        var delivered = Up();

        await Minutes(box, 11);

        delivered.ShouldHaveSingleItem().Message.ShouldContain("message 1");
    }

    [Fact]
    public async Task A_waiting_message_goes_as_soon_as_another_gets_through()
    {
        var box = Box();
        Down();
        box.Post(Message(1));
        await Minutes(box, 90);
        var delivered = Up();
        box.Post(Message(2, severity: AlertSeverity.Warning));

        await Pass(box, TimeSpan.FromSeconds(3));

        delivered.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_warning_that_is_over_is_given_up_with_its_cleared()
    {
        var box = Box();
        Down();
        box.Post(Message(severity: AlertSeverity.Warning));
        await Pass(box, TimeSpan.FromSeconds(3));
        box.Over(1);
        box.Post(Message(severity: AlertSeverity.Warning, what: PhoneEvent.Cleared));
        await Minutes(box, 10);
        var delivered = Up();

        await Minutes(box, 30);

        delivered.ShouldBeEmpty();
    }

    [Fact]
    public async Task Cleared_never_arrives_before_the_alert_it_clears()
    {
        var box = Box();
        Down();
        box.Post(Message(severity: AlertSeverity.Critical));
        // Tried once and failed: it waits five seconds for its next try.
        await Pass(box, TimeSpan.FromSeconds(3));
        _sender.Sent.Count.ShouldBe(1);
        box.Over(1);
        box.Post(Message(severity: AlertSeverity.Critical, what: PhoneEvent.Cleared));
        var delivered = Up();

        await Pass(box, TimeSpan.FromSeconds(3));
        delivered.ShouldBeEmpty("the cleared is due, but its alert has not got through");
        await Minutes(box, 3);

        delivered.Select(a => a.Event).ShouldBe([PhoneEvent.Raised, PhoneEvent.Cleared]);
    }

    [Fact]
    public async Task Cleared_does_not_overtake_its_alert_on_the_way_down()
    {
        var box = Box(_webhook);
        var arrived = new List<PhoneEvent>();
        // The alert is on its way until the test lets it arrive.
        var onItsWay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _webhook.Answer = async a =>
        {
            if (a.Event == PhoneEvent.Raised) await onItsWay.Task;
            lock (arrived) arrived.Add(a.Event);
            return new SendResult(SendOutcome.Sent);
        };
        box.Post(Message(severity: AlertSeverity.Critical));
        box.Over(1);
        box.Post(Message(severity: AlertSeverity.Critical, what: PhoneEvent.Cleared));

        var stopping = box.StopAsync(TimeSpan.FromSeconds(30));

        // Everything that goes at once is given to the sender before the stop first waits, on this thread: so it is all
        // there by now, with no time allowed for it. That is the alert and not its "cleared", which waits for it.
        _webhook.Sent.Select(m => m.Event).ShouldBe([PhoneEvent.Raised]);
        onItsWay.SetResult();
        await stopping;
        arrived.ShouldBe([PhoneEvent.Raised, PhoneEvent.Cleared]);
    }

    [Fact]
    public async Task No_cleared_on_the_way_down_for_an_alert_that_did_not_get_through()
    {
        var box = Box(_webhook);
        _webhook.Answer = a => Says(a.Event == PhoneEvent.Raised ? SendOutcome.Retry : SendOutcome.Sent);
        box.Post(Message(severity: AlertSeverity.Critical));
        box.Over(1);
        box.Post(Message(severity: AlertSeverity.Critical, what: PhoneEvent.Cleared));

        await box.StopAsync(TimeSpan.FromSeconds(10));

        _webhook.Sent.ShouldHaveSingleItem().Event.ShouldBe(PhoneEvent.Raised);
    }

    [Fact]
    public async Task No_cleared_for_an_alert_that_the_service_refused()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.Refused);
        box.Post(Message(severity: AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(3));
        var delivered = Up();
        box.Over(1);
        box.Post(Message(severity: AlertSeverity.Critical, what: PhoneEvent.Cleared));

        await Minutes(box, 3);

        delivered.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cleared_still_goes_for_an_alert_told_of_whose_reminder_was_refused()
    {
        var box = Box();
        var delivered = Up();
        box.Post(Message(severity: AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(3));
        _sender.Answer = _ => Says(SendOutcome.Refused);
        box.Post(Message(severity: AlertSeverity.Critical, what: PhoneEvent.Repeated));
        await Pass(box, TimeSpan.FromSeconds(3));
        delivered = Up();
        box.Post(Message(severity: AlertSeverity.Critical, what: PhoneEvent.Cleared));

        await Pass(box, TimeSpan.FromSeconds(3));

        delivered.ShouldHaveSingleItem().Event.ShouldBe(PhoneEvent.Cleared);
    }

    [Fact]
    public async Task An_alert_that_ends_after_a_long_outage_is_still_told_for_an_hour_after_it()
    {
        var box = Box();
        Down();
        box.Post(Message(severity: AlertSeverity.Critical));
        await Minutes(box, 90);
        box.Over(1);
        await Minutes(box, 11);
        var delivered = Up();

        await Minutes(box, 60);

        delivered.ShouldHaveSingleItem().Message.ShouldContain("message 1");
    }

    [Fact]
    public async Task An_alert_that_ended_is_given_up_an_hour_after_it_ended()
    {
        var box = Box();
        Down();
        box.Post(Message(severity: AlertSeverity.Critical));
        await Minutes(box, 90);
        box.Over(1);
        await Minutes(box, 75);
        var delivered = Up();

        await Minutes(box, 60);

        delivered.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_summary_that_failed_is_counted_by_its_alerts_in_the_next_and_each_line_says_when()
    {
        var box = Box(_webhook);
        var all = false;
        var delivered = new List<OutgoingAlert>();
        _webhook.Answer = a =>
        {
            if (a.Message == "message 10") all = true;
            if (!all && a.Message != "message 6") return Says(SendOutcome.Retry);
            delivered.Add(a);
            return Says(SendOutcome.Sent);
        };
        var happened = _time.Now.UtcDateTime;
        for (var id = 1; id <= 5; id++) box.Post(Message(id, AlertSeverity.Critical));
        await Minutes(box, 10);
        // Gets through: the five go as one summary, which fails.
        box.Post(Message(6, AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(1));
        for (var id = 7; id <= 9; id++) box.Post(Message(id, AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(1));
        box.Post(Message(10, AlertSeverity.Critical));

        await Pass(box, TimeSpan.FromSeconds(1));
        await Minutes(box, 3);

        delivered.Count.ShouldBe(3);
        var summary = delivered[2];
        summary.Title.ShouldContain("8 alerts");
        summary.Count.ShouldBe(8);
        var lines = summary.Message.Split('\n');
        lines.Length.ShouldBe(8);
        foreach (var id in new[] { 1, 2, 3, 4, 5, 7, 8, 9 }) lines.ShouldContain(l => l.EndsWith($"message {id}"));
        lines.ShouldAllBe(l => l.StartsWith("At "));
        lines.ShouldContain(l => l.StartsWith($"At {happened.ToLocalTime():HH:mm}: ") && l.EndsWith("message 1"));
    }

    [Fact]
    public async Task A_message_that_is_late_says_when_it_happened()
    {
        var box = Box();
        Down();
        var happened = _time.Now.UtcDateTime;
        box.Post(Message(severity: AlertSeverity.Critical));
        await Minutes(box, 20);
        var delivered = Up();

        await Minutes(box, 3);

        delivered.ShouldHaveSingleItem().Message.ShouldContain($"{happened.ToLocalTime():HH:mm}");
        var now = Up();
        box.Post(Message(2));
        await Pass(box, TimeSpan.FromSeconds(3));
        now.ShouldHaveSingleItem().Message.ShouldBe("message 2");
    }

    [Fact]
    public async Task A_channel_shown_to_work_is_no_longer_held_by_a_limit()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime.AddDays(7));
        box.Post(Message(severity: AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(3));
        var delivered = Up();

        box.Unblock();
        await Pass(box, TimeSpan.FromSeconds(1));

        delivered.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Many_messages_held_by_a_limit_go_as_one()
    {
        var box = Box(_webhook);
        _webhook.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime.AddHours(2));
        for (var i = 1; i <= 6; i++) box.Post(Message(i));
        await Pass(box, TimeSpan.FromSeconds(1));
        var delivered = Up(_webhook);

        await Pass(box, TimeSpan.FromHours(3));

        delivered.ShouldHaveSingleItem().Title.ShouldContain("6 alerts");
    }

    [Fact]
    public async Task A_clock_set_back_does_not_hold_a_retry()
    {
        var box = Box();
        Down();
        box.Post(Message(severity: AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(3));
        _time.Pass(TimeSpan.FromHours(-5));
        var delivered = Up();

        await Minutes(box, 3);

        delivered.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_channel_switched_off_sends_nothing_that_was_waiting()
    {
        var box = Box();
        Down();
        box.Post(Message(severity: AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(3));
        var delivered = Up();

        box.Drop();
        await Minutes(box, 10);

        delivered.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cancel_that_fails_is_tried_again()
    {
        var box = Box(_pushover);
        _pushover.Answer = _ => Task.FromResult(new SendResult(SendOutcome.Sent, Receipt: "r1"));
        var tries = 0;
        _pushover.Cancels = _ => new SendResult(++tries < 3 ? SendOutcome.Retry : SendOutcome.Sent);
        box.Post(Message(severity: AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(1));

        box.Over(1);
        await Minutes(box, 10);

        _pushover.Cancelled.Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_quota_warning_ends_when_the_allowance_is_back()
    {
        var box = Box(_pushover);
        _pushover.Answer = _ => Task.FromResult(new SendResult(SendOutcome.Sent, QuotaLow: true));
        box.Post(Message(1, AlertSeverity.Critical));
        await Pass(box, TimeSpan.FromSeconds(1));
        _alerts.All().ShouldContain(a => a.Key == "server.phone.quota" && !a.Resolved);
        _pushover.Answer = _ => Says(SendOutcome.Sent);
        box.Post(Message(2, AlertSeverity.Critical));

        await Pass(box, TimeSpan.FromSeconds(1));

        _alerts.All().ShouldContain(a => a.Key == "server.phone.quota" && a.Resolved);
    }

    // ---- What is sent ------------------------------------------------------------------------------------

    [Fact]
    public void A_park_that_could_not_be_saved_is_sent_as_a_fault() =>
        AlertGroups.Of(AlertCatalog.ParkNotSaved(1)).ShouldBe(AlertGroup.Faults);

    private static Alert Alerted(long id, string message, AlertSeverity severity, DateTime at) =>
        new(id, "slot1.link", severity, 1, "Link", message, message, at, at, 1, false, false, null, true, false);

    [Fact]
    public void A_path_in_an_alert_does_not_leave_the_computer()
    {
        var settings = new PhoneAlertSettings { On = true, Ntfy = new NtfyChannel(true, Topic: "t") };
        var rules = new PhoneRules(() => settings, _ => true, g => g.ToString(), 0);
        var said = @"Could not find file 'C:\Users\Jo Smith\GreenSwamp\x.json' on \\nas\share\a and D:\logs\b.txt";

        var sent = rules.Pass([Alerted(1, said, AlertSeverity.Error, _time.Now.UtcDateTime)], _time.Now.UtcDateTime)
            .ShouldHaveSingleItem().Alert;

        foreach (var text in new[] { sent.Message, sent.Details! })
        {
            text.ShouldContain("Could not find file");
            text.ShouldNotContain("Smith");
            text.ShouldNotContain("nas");
            text.ShouldNotContain("logs");
        }
    }

    [Fact]
    public void A_clock_set_back_does_not_hold_the_next_alert_for_hours()
    {
        var settings = new PhoneAlertSettings { On = true, Ntfy = new NtfyChannel(true, Topic: "t") };
        var rules = new PhoneRules(() => settings, _ => true, g => g.ToString(), 0);
        var now = _time.Now.UtcDateTime;
        rules.Pass([Alerted(1, "a", AlertSeverity.Error, now)], now).Count.ShouldBe(1);
        now = now.AddHours(-5);
        rules.Pass([Alerted(2, "b", AlertSeverity.Error, now)], now);

        rules.Pass([Alerted(2, "b", AlertSeverity.Error, now)], now.AddMinutes(11)).Count.ShouldBe(1);
    }

    [Fact]
    public void A_run_that_only_stages_a_mount_sends_nothing()
    {
        var saved = new PhoneAlertSettings { On = true };

        PhoneRules.Staged(saved, staged: true).On.ShouldBeFalse();
        PhoneRules.Staged(saved, staged: false).On.ShouldBeTrue();
    }

    // ---- The fix review of 24 December (docs/reviews/2026-12-24-fix-reviews.md) ----------------------------

    [Fact]
    public async Task What_waited_through_an_outage_does_not_arrive_as_forty_messages()
    {
        var box = Box();
        Down();
        for (var id = 1; id <= 40; id++)
        {
            box.Post(Message(id, AlertSeverity.Critical));
            await Minutes(box, 10);
        }
        var delivered = Up();

        await Pass(box, TimeSpan.FromMinutes(10));

        delivered.Count.ShouldBeLessThanOrEqualTo(2, "the one that got through, and the rest as one");
        var said = string.Join('\n', delivered.Select(d => d.Message)).Split('\n');
        for (var id = 1; id <= 40; id++) said.ShouldContain(l => l.EndsWith($"message {id}"), $"alert {id} is told of");
        delivered.ShouldAllBe(d => d.Severity == AlertSeverity.Critical);
    }

    [Fact]
    public async Task A_reminder_of_an_alert_not_yet_heard_of_takes_the_place_of_the_one_waiting()
    {
        var box = Box();
        Down();
        box.Post(Message(1, AlertSeverity.Critical));
        for (var i = 0; i < 5; i++)
        {
            await Minutes(box, 10);
            box.Post(Message(1, AlertSeverity.Critical, PhoneEvent.Repeated) with { Message = $"still happening {i}" });
        }
        await Minutes(box, 3);
        var delivered = Up();

        await Pass(box, TimeSpan.FromMinutes(10));

        var one = delivered.ShouldHaveSingleItem();
        one.Message.ShouldContain("still happening 4");
        one.Event.ShouldBe(PhoneEvent.Raised, "it is the first that is heard of it");
    }

    [Fact]
    public async Task The_summary_after_an_outage_tells_each_alert_once_and_keeps_cleared_behind_it()
    {
        var box = Box();
        Down();
        for (var id = 1; id <= 6; id++) box.Post(Message(id, AlertSeverity.Critical));
        await Minutes(box, 10);
        box.Post(Message(2, AlertSeverity.Info, PhoneEvent.Cleared) with { Message = "cleared 2" });
        await Minutes(box, 10);
        var delivered = Up();

        await Pass(box, TimeSpan.FromMinutes(10));
        await Pass(box, TimeSpan.FromSeconds(3));

        var told = delivered.FindIndex(d => d.Message.Contains("message 2"));
        var cleared = delivered.FindIndex(d => d.Message.Contains("cleared 2"));
        told.ShouldBeGreaterThanOrEqualTo(0);
        cleared.ShouldBeGreaterThan(told);
        delivered.Count.ShouldBeLessThanOrEqualTo(3);
    }

    [Fact]
    public async Task A_rate_limit_whose_time_is_past_is_not_tried_every_second()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime.AddHours(-1));
        box.Post(Message(severity: AlertSeverity.Critical));

        for (var i = 0; i < 600; i++) await Pass(box, TimeSpan.FromSeconds(1));

        // Held a minute, then two, then four.
        _sender.Sent.Count.ShouldBe(4);
    }

    [Fact]
    public async Task Rate_limits_one_after_another_wait_longer_each_time_up_to_an_hour()
    {
        var box = Box();
        var tries = new List<DateTime>();
        _sender.Answer = _ =>
        {
            tries.Add(_time.Now.UtcDateTime);
            return Says(SendOutcome.RateLimited, _time.Now.UtcDateTime);
        };
        box.Post(Message(severity: AlertSeverity.Critical));

        await Minutes(box, 6 * 60);

        var waits = tries.Zip(tries.Skip(1), (a, b) => (b - a).TotalMinutes).ToList();
        waits.Take(7).ShouldBe([1, 2, 4, 8, 16, 32, 60]);
        waits.Skip(7).ShouldAllBe(w => w == 60);
    }

    [Fact]
    public async Task A_send_that_gets_through_ends_the_longer_waits()
    {
        var box = Box();
        _sender.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime);
        box.Post(Message(1, AlertSeverity.Critical));
        await Minutes(box, 20);
        Up();
        await Minutes(box, 60);
        var before = _sender.Sent.Count;
        _sender.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime);
        box.Post(Message(2, AlertSeverity.Critical));

        await Pass(box, TimeSpan.FromSeconds(3));
        await Pass(box, TimeSpan.FromSeconds(61));

        (_sender.Sent.Count - before).ShouldBe(2, "the first wait is a minute again");
    }

    [Fact]
    public async Task A_test_whose_channel_faults_says_so_and_does_not_throw()
    {
        var setup = Setup();
        _sender.Answer = _ => throw new ArgumentOutOfRangeException("seconds");

        var problem = await setup.TestAsync(ChannelSet.Ntfy, default);

        problem.ShouldNotBeNullOrEmpty();
    }

    // ---- The fix review of 25 December (docs/reviews/2026-12-25-fix-reviews.md) ----------------------------

    private OutgoingAlert Cleared(long id, AlertSeverity severity = AlertSeverity.Error) =>
        Message(id, severity, PhoneEvent.Cleared) with { Message = $"cleared {id}" };

    // Every line that reached the phone, in the order it came.
    private static List<string> Lines(List<OutgoingAlert> delivered) =>
        [.. delivered.SelectMany(d => d.Message.Split('\n'))];

    [Fact]
    public async Task A_cleared_is_not_joined_to_another_alert_and_sent_ahead_of_its_own()
    {
        var box = Box();
        Down();
        box.Post(Message(1));
        // Tried once and failed: it waits five seconds for its next try.
        await Pass(box, TimeSpan.FromSeconds(3));
        _sender.Sent.Count.ShouldBe(1);
        box.Over(1);
        box.Post(Cleared(1));
        box.Post(Message(2, AlertSeverity.Critical));
        var delivered = Up();

        // The second alert is due, and the first is not yet.
        await Pass(box, TimeSpan.FromSeconds(3));
        await Minutes(box, 3);

        var said = Lines(delivered);
        var told = said.FindIndex(l => l.EndsWith("message 1"));
        told.ShouldBeGreaterThanOrEqualTo(0);
        said.FindIndex(l => l.EndsWith("cleared 1")).ShouldBeGreaterThan(told);
        said.ShouldContain(l => l.EndsWith("message 2"));
    }

    [Fact]
    public async Task No_cleared_goes_with_another_alert_for_an_alert_that_was_given_up()
    {
        var box = Box();
        Down();
        box.Post(Message(1));
        await Minutes(box, 1);
        box.Over(1);
        box.Post(Cleared(1));
        await Minutes(box, 5);
        box.Post(Message(2, AlertSeverity.Critical));
        // The first alert ended over an hour ago, and is given up.
        await Minutes(box, 70);
        var delivered = Up();

        await Minutes(box, 15);

        var said = Lines(delivered);
        said.ShouldHaveSingleItem().ShouldEndWith("message 2");
    }

    [Fact]
    public async Task No_cleared_for_an_alert_whose_message_was_dropped_with_the_channel_off()
    {
        var box = Box();
        Down();
        box.Post(Message(1));
        await Pass(box, TimeSpan.FromSeconds(3));
        _sender.Sent.Count.ShouldBe(1);
        box.Drop();
        var delivered = Up();
        box.Over(1);
        box.Post(Cleared(1));

        await Minutes(box, 3);

        delivered.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_cleared_still_goes_for_an_alert_told_of_before_the_channel_was_off()
    {
        var box = Box();
        Up();
        box.Post(Message(1));
        await Pass(box, TimeSpan.FromSeconds(3));
        Down();
        box.Post(Message(1, what: PhoneEvent.Repeated));
        await Pass(box, TimeSpan.FromSeconds(3));
        box.Drop();
        var delivered = Up();
        box.Over(1);
        box.Post(Cleared(1));

        await Minutes(box, 3);

        delivered.ShouldHaveSingleItem().Event.ShouldBe(PhoneEvent.Cleared);
    }

    [Fact]
    public async Task No_cleared_for_an_alert_pushed_out_of_a_full_queue()
    {
        var box = Box(_webhook);
        box.Post(Message(1, AlertSeverity.Warning));
        for (var id = 2; id <= 501; id++) box.Post(Message(id));
        await box.PumpAsync();
        _webhook.Sent.Count.ShouldBe(500);
        box.Over(1);
        box.Post(Cleared(1, AlertSeverity.Warning));

        await box.PumpAsync();

        _webhook.Sent.ShouldNotContain(m => m.AlertId == 1);
    }

    [Fact]
    public void No_cleared_for_an_alert_that_was_waiting_when_phone_alerts_were_switched_off_and_on_again()
    {
        var settings = new PhoneAlertSettings { On = true, Ntfy = new NtfyChannel(true, Topic: "t") };
        var readOff = 0;
        var rules = new PhoneRules(() =>
        {
            var now = Volatile.Read(ref settings);
            if (!now.On) Interlocked.Increment(ref readOff);
            return now;
        }, _ => true, g => g.ToString(), 0);
        var phone = new PhoneAlerts(_alerts, rules, [_sender], _time);
        try
        {
            // It waits two seconds for others to join it, and the clock stands still: it is not tried.
            _alerts.Raise(AlertCatalog.Link(1), AlertSeverity.Critical, 1, "Link", "Lost");
            Volatile.Write(ref settings, settings with { On = false });
            // A change is looked at within a quarter of a second, which saves waiting for the next second's look.
            _alerts.Raise(AlertCatalog.Link(3), AlertSeverity.Critical, 3, "Link", "Lost");
            // A look reads the settings twice, the first time to drop what waits: three reads are a whole look.
            SessionHarness.Until(() => Volatile.Read(ref readOff) >= 3, "a look with phone alerts off");
            Volatile.Write(ref settings, settings with { On = true });
            _alerts.Resolve(AlertCatalog.Link(1));
            _alerts.Raise(AlertCatalog.Link(2), AlertSeverity.Critical, 2, "Link", "Lost");
        }
        catch
        {
            phone.Dispose();
            throw;
        }

        // Closing looks once more and sends what waits of the critical alerts, a "cleared" last: nothing is to come.
        phone.Dispose();

        _sender.Sent.Select(m => (m.Event, m.Key)).ShouldBe([(PhoneEvent.Raised, AlertCatalog.Link(2))]);
    }

    [Fact]
    public async Task Alerts_that_came_and_went_in_an_outage_arrive_as_one_message_with_their_cleareds()
    {
        var box = Box(_webhook);
        Down(_webhook);
        for (var id = 1; id <= 8; id++)
        {
            box.Post(Message(id));
            await Minutes(box, 2);
            box.Over(id);
            box.Post(Cleared(id));
            await Minutes(box, 1);
        }
        await Minutes(box, 6);
        var delivered = Up(_webhook);

        await Minutes(box, 3);

        delivered.Count.ShouldBeLessThanOrEqualTo(3, "more than three that waited go as one");
        var said = Lines(delivered);
        said.Count.ShouldBe(16, "each is said once");
        for (var id = 1; id <= 8; id++)
        {
            var told = said.FindIndex(l => l.EndsWith($"message {id}"));
            told.ShouldBeGreaterThanOrEqualTo(0, $"alert {id} is told of");
            said.FindIndex(l => l.EndsWith($"cleared {id}")).ShouldBeGreaterThan(told, $"alert {id} ends after it");
        }
    }

    [Fact]
    public async Task Alerts_that_came_while_a_limit_held_the_channel_go_as_one_when_it_ends()
    {
        var box = Box(_webhook);
        _webhook.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime.AddMinutes(5));
        box.Post(Message(1));
        await Pass(box, TimeSpan.FromSeconds(1));
        _webhook.Sent.Count.ShouldBe(1);
        for (var id = 2; id <= 10; id++)
        {
            box.Post(Message(id));
            await Pass(box, TimeSpan.FromSeconds(20));
        }
        _webhook.Sent.Count.ShouldBe(1, "the channel is held");
        var delivered = Up(_webhook);

        await Minutes(box, 6);

        var one = delivered.ShouldHaveSingleItem();
        one.Title.ShouldContain("10 alerts");
        var said = one.Message.Split('\n');
        said.ShouldAllBe(l => l.StartsWith("At "));
        for (var id = 1; id <= 10; id++) said.ShouldContain(l => l.EndsWith($"message {id}"), $"alert {id} is told of");
    }

    [Fact]
    public async Task Three_that_came_while_a_limit_held_the_channel_still_go_separately()
    {
        var box = Box(_webhook);
        _webhook.Answer = _ => Says(SendOutcome.RateLimited, _time.Now.UtcDateTime.AddMinutes(5));
        box.Post(Message(1));
        await Pass(box, TimeSpan.FromSeconds(1));
        box.Post(Message(2));
        box.Post(Message(3));
        var delivered = Up(_webhook);

        await Minutes(box, 6);

        delivered.Count.ShouldBe(3);
        delivered.ShouldAllBe(d => d.Title == "GS Mount 1 · LinkLost");
        for (var id = 1; id <= 3; id++) delivered.ShouldContain(d => d.Message.EndsWith($"message {id}"));
    }

    [Fact]
    public async Task Each_alert_of_a_joined_message_has_its_own_time_in_a_summary()
    {
        var box = Box();
        Down();
        _time.Pass(TimeSpan.FromSeconds(59));
        var first = _time.Now.UtcDateTime;
        box.Post(Message(1));
        _time.Pass(TimeSpan.FromSeconds(1.5));
        var second = _time.Now.UtcDateTime;
        box.Post(Message(2));
        // The two go as one, which fails; and three more after it, each by itself.
        await Pass(box, TimeSpan.FromSeconds(1));
        _sender.Sent.ShouldHaveSingleItem().Title.ShouldContain("2 alerts");
        for (var id = 3; id <= 5; id++)
        {
            box.Post(Message(id));
            await Pass(box, TimeSpan.FromSeconds(3));
        }
        _sender.Sent.Count.ShouldBeGreaterThanOrEqualTo(4);
        // The service is back as the sixth is tried, after whatever else was due at that moment.
        var (up, delivered) = (false, new List<OutgoingAlert>());
        _sender.Answer = a =>
        {
            if (a.Message == "message 6") up = true;
            if (!up) return Says(SendOutcome.Retry);
            delivered.Add(a);
            return Says(SendOutcome.Sent);
        };
        box.Post(Message(6));

        await Pass(box, TimeSpan.FromSeconds(3));
        await Minutes(box, 3);

        delivered.Count.ShouldBe(2);
        var summary = delivered[1];
        summary.Title.ShouldContain("5 alerts");
        var said = summary.Message.Split('\n');
        said.Length.ShouldBe(5);
        said.ShouldAllBe(l => l.StartsWith("At "));
        $"{second.ToLocalTime():HH:mm}".ShouldNotBe($"{first.ToLocalTime():HH:mm}");
        said.ShouldContain(l => l.StartsWith($"At {first.ToLocalTime():HH:mm}: ") && l.EndsWith("message 1"));
        said.ShouldContain(l => l.StartsWith($"At {second.ToLocalTime():HH:mm}: ") && l.EndsWith("message 2"));
    }

    [Fact]
    public async Task A_cleared_comes_after_its_alert_in_a_summary_though_the_alert_is_in_a_later_one_of_waking()
    {
        var box = Box(_webhook);
        // The service is back as the fifth is tried, after whatever else was due at that moment.
        var (up, delivered) = (false, new List<OutgoingAlert>());
        _webhook.Answer = a =>
        {
            if (a.Message == "message 5") up = true;
            if (!up) return Says(SendOutcome.Retry);
            delivered.Add(a);
            return Says(SendOutcome.Sent);
        };
        box.Post(Message(1));
        await Minutes(box, 10);
        box.Over(1);
        box.Post(Cleared(1));
        await Minutes(box, 6);
        // Asleep and awake again: the alert is old enough for the summary made on waking, its "cleared" is not.
        box.Pause();
        box.Resume();
        for (var id = 2; id <= 4; id++) box.Post(Message(id));
        await Minutes(box, 1);
        box.Post(Message(5));

        await Minutes(box, 3);

        delivered.Count.ShouldBe(2);
        var said = Lines(delivered);
        var told = said.FindIndex(l => l.EndsWith("message 1"));
        told.ShouldBeGreaterThanOrEqualTo(0);
        said.FindIndex(l => l.EndsWith("cleared 1")).ShouldBeGreaterThan(told);
    }

    [Fact]
    public async Task Worse_news_of_an_alert_does_not_wait_for_the_next_try_of_the_message_it_replaces()
    {
        var box = Box();
        Down();
        box.Post(Message(1));
        // Failing for over an hour, it is tried every ten minutes, and was a minute ago.
        await Minutes(box, 82);
        var delivered = Up();
        box.Post(Message(1, AlertSeverity.Critical, PhoneEvent.Worse) with { Message = "now critical" });

        await Pass(box, TimeSpan.FromSeconds(3));

        var one = delivered.ShouldHaveSingleItem();
        one.Severity.ShouldBe(AlertSeverity.Critical);
        one.Message.ShouldEndWith("now critical");
    }

    [Fact]
    public async Task An_alert_that_becomes_an_emergency_while_it_waits_goes_by_itself()
    {
        var box = Box(_pushover);
        var delivered = Up(_pushover);
        box.Post(Message(1));
        box.Post(Message(2, AlertSeverity.Warning));
        box.Post(Message(1, AlertSeverity.Critical, PhoneEvent.Worse) with { Message = "now critical" });

        await Pass(box, TimeSpan.FromSeconds(3));

        delivered.Count.ShouldBe(2);
        var emergency = delivered.Single(d => d.Severity == AlertSeverity.Critical);
        (emergency.AlertId, emergency.Message).ShouldBe((1, "now critical"));
        delivered.ShouldContain(d => d.Message == "message 2");
    }

    // ---- The card ----------------------------------------------------------------------------------------

    private PhoneSetup Setup(Action<ChannelSet>? works = null, IAlertService? alerts = null) => new(
        _h.Settings, _secrets, [_sender, _pushover, _webhook], _ => new PhoneStatus(null, null), works: works,
        alerts: alerts);

    private PhoneAlertsViewModel View() => new(Setup());

    [Fact]
    public void A_page_left_open_does_not_undo_what_was_saved_since()
    {
        var old = View();
        var view = View();
        (view.On, view.NtfyOn, view.NtfyTopic, view.WebhookOn, view.WebhookUrl) =
            (true, true, "gsm-abcdefghijkl", true, "https://hook.test/x");
        view.AddHeader();
        (view.Headers[0].Name, view.Headers[0].Value) = ("X-Api-Key", "secret");
        view.Save().ShouldBeTrue();
        old.Cooldown = "30";

        old.Save().ShouldBeTrue();

        var saved = _h.Settings.Server.PhoneAlerts;
        (saved.On, saved.Ntfy.On, saved.Ntfy.Topic, saved.Webhook.On, saved.CooldownMinutes)
            .ShouldBe((true, true, "gsm-abcdefghijkl", true, 30));
        saved.Webhook.HeaderNames.ShouldBe(["X-Api-Key"]);
        _secrets.Get(SecretNames.Header("X-Api-Key")).ShouldBe("secret");
    }

    [Fact]
    public void A_page_left_open_does_not_drop_a_header_added_since()
    {
        var old = View();
        var view = View();
        (view.On, view.WebhookOn, view.WebhookUrl) = (true, true, "https://hook.test/x");
        view.AddHeader();
        (view.Headers[0].Name, view.Headers[0].Value) = ("X-Api-Key", "secret");
        view.Save().ShouldBeTrue();
        old.AddHeader();
        (old.Headers[0].Name, old.Headers[0].Value) = ("X-Other", "other");

        old.Save().ShouldBeTrue(old.ErrorMessage);

        _h.Settings.Server.PhoneAlerts.Webhook.HeaderNames.ShouldBe(["X-Api-Key", "X-Other"]);
        _secrets.Get(SecretNames.Header("X-Api-Key")).ShouldBe("secret");
        _secrets.Get(SecretNames.Header("X-Other")).ShouldBe("other");
    }

    [Fact]
    public void A_header_removed_on_a_page_left_open_goes_and_one_added_since_stays()
    {
        var first = View();
        (first.On, first.WebhookOn, first.WebhookUrl) = (true, true, "https://hook.test/x");
        first.AddHeader();
        (first.Headers[0].Name, first.Headers[0].Value) = ("X-Old", "old");
        first.Save().ShouldBeTrue();
        var stale = View();
        var view = View();
        view.AddHeader();
        (view.Headers[1].Name, view.Headers[1].Value) = ("X-Api-Key", "secret");
        view.Save().ShouldBeTrue();
        stale.RemoveHeader(stale.Headers[0]);

        stale.Save().ShouldBeTrue(stale.ErrorMessage);

        _h.Settings.Server.PhoneAlerts.Webhook.HeaderNames.ShouldBe(["X-Api-Key"]);
        _secrets.Get(SecretNames.Header("X-Api-Key")).ShouldBe("secret");
        _secrets.Get(SecretNames.Header("X-Old")).ShouldBeNull();
    }

    [Fact]
    public void A_token_does_not_follow_to_another_ntfy_server()
    {
        var view = View();
        (view.On, view.NtfyOn, view.NtfyTopic, view.NtfyToken) = (true, true, "gsm-abcdefghijkl", "tk_old");
        view.Save().ShouldBeTrue();
        view.NtfyServer = "https://ntfy.example.org";

        view.Save().ShouldBeFalse();

        view.ErrorMessage!.ShouldContain("token");
        _h.Settings.Server.PhoneAlerts.Ntfy.Server.ShouldBe("https://ntfy.sh");
        view.NtfyToken = "tk_new";
        view.Save().ShouldBeTrue();
        _secrets.Get(SecretNames.NtfyToken).ShouldBe("tk_new");
    }

    [Fact]
    public void The_old_token_is_gone_before_the_new_server_is_saved()
    {
        var view = View();
        (view.On, view.NtfyOn, view.NtfyTopic, view.NtfyToken) = (true, true, "gsm-abcdefghijkl", "tk_old");
        view.Save().ShouldBeTrue();
        // What a message sent at that moment would carry, and where to.
        var seen = new List<(string Server, string? Token)>();
        _h.Settings.ServerChanged += (_, _) =>
            seen.Add((_h.Settings.Server.PhoneAlerts.Ntfy.Server, _secrets.Get(SecretNames.NtfyToken)));
        (view.NtfyServer, view.NtfyToken) = ("https://ntfy.example.org", "tk_new");

        view.Save().ShouldBeTrue();

        seen.ShouldNotBeEmpty();
        seen.ShouldNotContain(("https://ntfy.example.org", "tk_old"));
        _secrets.Get(SecretNames.NtfyToken).ShouldBe("tk_new");
    }

    [Fact]
    public void A_refused_save_of_another_server_leaves_the_token_as_it_was()
    {
        var view = View();
        (view.On, view.NtfyOn, view.NtfyTopic, view.NtfyToken) = (true, true, "gsm-abcdefghijkl", "tk_old");
        view.Save().ShouldBeTrue();
        (view.NtfyServer, view.NtfyToken) = ("not an address", "tk_new");

        view.Save().ShouldBeFalse();

        _h.Settings.Server.PhoneAlerts.Ntfy.Server.ShouldBe("https://ntfy.sh");
        _secrets.Get(SecretNames.NtfyToken).ShouldBe("tk_old");
    }

    [Fact]
    public void A_channel_on_with_no_saved_secret_is_said_at_once()
    {
        _h.Settings.UpdateServer(s => s with
        {
            PhoneAlerts = new PhoneAlertSettings { On = true, Pushover = new PushoverChannel(true) }
        });

        var setup = Setup(alerts: _alerts);

        setup.SecretsProblem!.ShouldContain("Pushover");
        _alerts.All().ShouldContain(a => a.Key == "server.phone.pushover" && !a.Resolved);
    }

    [Fact]
    public async Task A_test_that_gets_through_says_that_the_channel_works()
    {
        var works = new List<ChannelSet>();
        var view = new PhoneAlertsViewModel(Setup(works.Add));
        _pushover.Answer = _ => Says(SendOutcome.Refused);

        await view.TestAsync(ChannelSet.Pushover);
        await view.TestAsync(ChannelSet.Ntfy);

        works.ShouldBe([ChannelSet.Ntfy]);
    }
}
