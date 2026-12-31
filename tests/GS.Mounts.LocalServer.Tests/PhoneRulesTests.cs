// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Phone;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Which alerts go to the phone, and when (docs/specs/phone-alerts.md).</summary>
public sealed class PhoneRulesTests
{
    private const ChannelSet Two = ChannelSet.Ntfy | ChannelSet.Pushover;

    private static readonly DateTime Start = new(2026, 12, 17, 2, 14, 0, DateTimeKind.Utc);

    private PhoneAlertSettings _settings = new()
    {
        On = true, Ntfy = new NtfyChannel(true, Topic: "t"), Pushover = new PushoverChannel(true)
    };
    private bool _connected = true;
    private bool _tracking = true;
    private DateTime _now = Start;
    private PhoneRules? _rules;

    private PhoneRules Rules => _rules ??= new PhoneRules(
        () => _settings, _ => _connected, g => g.ToString(), after: 10, _ => _tracking);

    private IReadOnlyList<PhoneSend> Pass(params Alert[] alerts) => Rules.Pass(alerts, _now);

    private void Later(int minutes) => _now = _now.AddMinutes(minutes);

    private static Alert Alert(
        long id = 11, string key = "slot1.link", AlertSeverity severity = AlertSeverity.Error, int count = 1,
        bool lasting = true, bool resolved = false, bool quiet = false, bool read = false) =>
        new(id, key, severity, 1, "Link", "The link is down", null, Start, Start, count, read, resolved,
            resolved ? Start.AddMinutes(3) : null, lasting, quiet);

    private static Alert Critical(long id = 11, int count = 1) =>
        Alert(id, "slot1.fault.Limit", AlertSeverity.Critical, count);

    [Fact]
    public void A_new_critical_goes_to_every_channel_that_is_on()
    {
        var sent = Pass(Critical()).ShouldHaveSingleItem();

        sent.To.ShouldBe(Two);
        sent.Alert.Event.ShouldBe(PhoneEvent.Raised);
        sent.Alert.Title.ShouldBe("GS Mount 1 · LimitHit");
        Pass(Critical()).ShouldBeEmpty("nothing has changed");
    }

    [Fact]
    public void A_repeat_within_the_cooldown_is_held_then_sent_once_with_the_count()
    {
        Pass(Alert()).ShouldHaveSingleItem();
        Later(1);
        Pass(Alert(count: 5)).ShouldBeEmpty();
        Later(8);
        Pass(Alert(count: 14)).ShouldBeEmpty();
        Later(1);

        var sent = Pass(Alert(count: 14)).ShouldHaveSingleItem().Alert;

        sent.Event.ShouldBe(PhoneEvent.Repeated);
        sent.Message.ShouldContain("still happening, 14 times since");
        Later(60);
        Pass(Alert(count: 14)).ShouldBeEmpty();
    }

    // An event is over as it happens: a second one is not the first still going on.
    [Fact]
    public void An_event_that_repeats_is_counted_and_not_said_to_be_still_happening()
    {
        Alert Slew(int count) => Alert(11, "slot1.slew", count: count, lasting: false);
        Pass(Slew(1));
        Later(11);

        var again = Pass(Slew(2)).ShouldHaveSingleItem().Alert;

        again.Message.ShouldBe($"The link is down (2 times since {Start.ToLocalTime():HH:mm})");
    }

    [Fact]
    public void A_first_time_on_another_day_is_given_with_its_date()
    {
        Pass(Alert());
        _now = Start.AddDays(2);

        var again = Pass(Alert(count: 2)).ShouldHaveSingleItem().Alert;

        again.Message.ShouldContain($"2 times since {Start.ToLocalTime():MM-dd HH:mm})");
    }

    // Each is another program gone, not the same trouble going on; three in a cooldown, so that one that keeps
    // crashing does not fill the phone.
    [Fact]
    public void A_program_that_ends_is_told_at_once_three_times_in_a_cooldown()
    {
        Alert Exited(int count) => Alert(
            11, AlertCatalog.WatchdogExitedTracking(1), AlertSeverity.Warning, count, lasting: false);
        var told = new List<int>();
        for (var count = 1; count <= 4; count++)
        {
            told.AddRange(Pass(Exited(count)).Select(s => s.Alert.Count));
            Later(1);
        }
        told.ShouldBe([1, 2, 3]);
        Later(10);

        Pass(Exited(4)).ShouldHaveSingleItem().Alert.Count.ShouldBe(4);
    }

    [Fact]
    public void A_critical_new_alert_ignores_the_cooldown()
    {
        Pass(Critical(11));
        Later(1);

        Pass(Critical(12)).ShouldHaveSingleItem();
    }

    [Fact]
    public void A_critical_that_keeps_coming_back_is_sent_three_times_then_held()
    {
        var sent = new List<long>();
        for (var id = 11; id <= 15; id++)
        {
            sent.AddRange(Pass(Critical(id)).Select(s => s.Alert.AlertId));
            // The last stays open: held news that resolves is dropped.
            if (id < 15) Pass(Critical(id) with { Resolved = true, ResolvedUtc = Start });
        }
        sent.ShouldBe([11, 12, 13]);

        Later(10);

        Pass(Critical(15)).ShouldHaveSingleItem().Alert.AlertId.ShouldBe(15);
    }

    [Fact]
    public void A_warning_that_becomes_critical_goes_at_once()
    {
        Pass(Alert(severity: AlertSeverity.Warning)).ShouldHaveSingleItem();

        Pass(Alert(severity: AlertSeverity.Critical, count: 2)).ShouldHaveSingleItem().Alert.Event
            .ShouldBe(PhoneEvent.Worse);
    }

    [Fact]
    public void A_critical_that_drops_to_warning_sends_nothing()
    {
        Pass(Critical());
        Later(30);

        Pass(Alert(11, "slot1.fault.Limit", AlertSeverity.Warning)).ShouldBeEmpty();
    }

    [Fact]
    public void Held_news_that_resolves_is_dropped()
    {
        Pass(Alert(11)).ShouldHaveSingleItem();
        Pass(Alert(11, resolved: true)).ShouldHaveSingleItem().Alert.Event.ShouldBe(PhoneEvent.Cleared);
        Pass(Alert(12)).ShouldBeEmpty("within the cooldown");
        Pass(Alert(12, resolved: true)).ShouldBeEmpty("it was never sent, so nothing clears");
        Later(30);
        Pass(Alert(12, resolved: true)).ShouldBeEmpty();
    }

    [Fact]
    public void A_link_lost_again_is_sent_when_the_cooldown_ends()
    {
        Pass(Alert(11));
        Pass(Alert(11, resolved: true));
        Pass(Alert(12)).ShouldBeEmpty();
        Later(10);

        Pass(Alert(12)).ShouldHaveSingleItem().Alert.Event.ShouldBe(PhoneEvent.Raised);
    }

    [Fact]
    public void Limit_hit_unticked_is_not_sent_even_when_critical_but_other_critical_alerts_still_are()
    {
        _settings = _settings with
        {
            Groups = new Dictionary<AlertGroup, ChannelSet>
            {
                [AlertGroup.LimitHit] = ChannelSet.None, [AlertGroup.LinkLost] = ChannelSet.Pushover
            }
        };

        Pass(Critical()).ShouldBeEmpty("the user turned limit hits off");
        Pass(Alert(12)).ShouldHaveSingleItem().To.ShouldBe(ChannelSet.Pushover);
        // Another Critical alert is not in that group: it goes to every channel that is on, as before.
        Pass(Alert(13, "slot1.fault.TimedOut", AlertSeverity.Critical)).ShouldHaveSingleItem().To.ShouldBe(Two);
    }

    [Fact]
    public void Limit_hit_ticked_on_one_channel_goes_to_that_channel_only()
    {
        _settings = _settings with
        {
            Groups = new Dictionary<AlertGroup, ChannelSet> { [AlertGroup.LimitHit] = ChannelSet.Pushover }
        };

        Pass(Critical()).ShouldHaveSingleItem().To.ShouldBe(ChannelSet.Pushover);
    }

    [Fact]
    public void Nothing_goes_with_the_master_switch_off_nor_after_it_is_turned_on()
    {
        _settings = _settings with { On = false };
        Pass(Critical()).ShouldBeEmpty();

        _settings = _settings with { On = true };

        Pass(Critical()).ShouldBeEmpty();
    }

    [Fact]
    public void A_resolved_condition_sends_one_cleared()
    {
        Pass(Alert());

        var cleared = Pass(Alert(resolved: true)).ShouldHaveSingleItem().Alert;

        cleared.Event.ShouldBe(PhoneEvent.Cleared);
        cleared.Message.ShouldBe("Cleared after 3 min: The link is down");
        Pass(Alert(resolved: true)).ShouldBeEmpty();
    }

    [Fact]
    public void Cleared_can_be_turned_off()
    {
        _settings = _settings with { SendCleared = false };
        Pass(Alert());

        Pass(Alert(resolved: true)).ShouldBeEmpty();
    }

    [Fact]
    public void An_event_never_sends_cleared()
    {
        Pass(Alert(key: "slot1.slew", lasting: false)).ShouldHaveSingleItem();

        Pass(Alert(key: "slot1.slew", lasting: false, resolved: true)).ShouldBeEmpty();
    }

    [Fact]
    public void No_cleared_for_a_mount_not_connected()
    {
        Pass(Alert());
        _connected = false;
        Pass(Alert(resolved: true)).ShouldBeEmpty();
        _connected = true;

        Pass(Alert(resolved: true)).ShouldBeEmpty();
    }

    // A limit that stops the mount ends the warning that it is near, as a flip does.
    [Fact]
    public void A_flip_warning_is_cleared_for_a_mount_that_still_tracks_and_not_for_one_that_was_stopped()
    {
        Alert Warning(long id, bool resolved = false) =>
            Alert(id, AlertCatalog.FlipOverdue(1), AlertSeverity.Warning, resolved: resolved);
        Pass(Warning(11)).ShouldHaveSingleItem();
        Pass(Warning(11, resolved: true)).ShouldHaveSingleItem().Alert.Event.ShouldBe(PhoneEvent.Cleared);
        Later(10);
        Pass(Warning(12)).ShouldHaveSingleItem();

        _tracking = false;
        Pass(Warning(12, resolved: true), Critical(13)).ShouldHaveSingleItem().Alert.AlertId.ShouldBe(13);

        _tracking = true;
        Pass(Warning(12, resolved: true), Critical(13)).ShouldBeEmpty("tracking again is no cure either");
    }

    [Fact]
    public void A_second_park_is_news_after_the_cooldown()
    {
        _settings = _settings with
        {
            Groups = new Dictionary<AlertGroup, ChannelSet> { [AlertGroup.ParkDone] = ChannelSet.Ntfy }
        };
        Alert Park(int count) =>
            Alert(11, "slot1.park.done", AlertSeverity.Info, count, lasting: false, quiet: true);
        Pass(Park(1)).ShouldHaveSingleItem().To.ShouldBe(ChannelSet.Ntfy);
        Later(30);

        var again = Pass(Park(2)).ShouldHaveSingleItem().Alert;

        again.Event.ShouldBe(PhoneEvent.Raised);
        again.Message.ShouldNotContain("still happening");
    }

    [Fact]
    public void Quiet_alerts_are_not_sent_except_park_done() =>
        Pass(Alert(quiet: true)).ShouldBeEmpty();

    [Fact]
    public void Read_alerts_are_not_sent() => Pass(Alert(read: true)).ShouldBeEmpty();

    [Fact]
    public void Alerts_saved_by_the_last_run_are_not_sent() => Pass(Critical(10)).ShouldBeEmpty();

    [Fact]
    public void Keys_in_no_group_are_not_sent()
    {
        Pass(Alert(11, "server.phone.ntfy", AlertSeverity.Warning)).ShouldBeEmpty();
        Pass(Alert(12, "log.1.X.failed", AlertSeverity.Critical)).ShouldBeEmpty();
    }
}
