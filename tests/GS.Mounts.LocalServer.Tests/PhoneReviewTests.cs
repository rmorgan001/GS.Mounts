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
        await Pass(box, TimeSpan.FromSeconds(1));
        box.Over(1);
        box.Post(Message(severity: AlertSeverity.Critical, what: PhoneEvent.Cleared));
        var delivered = Up();

        await Pass(box, TimeSpan.FromSeconds(3));
        await Minutes(box, 3);

        delivered.Select(a => a.Event).ShouldBe([PhoneEvent.Raised, PhoneEvent.Cleared]);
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
