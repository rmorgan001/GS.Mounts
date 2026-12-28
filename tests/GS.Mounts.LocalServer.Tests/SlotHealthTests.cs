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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.State;
using GS.Mounts.LocalServer.Health;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Health found for the server's own mounts, on the simulator.</summary>
public sealed class SlotHealthTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly AlertService _alerts;
    private readonly SlotManager _slots;

    public SlotHealthTests()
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

    private MountSession Session => _slots[1];

    private MountHealth Evaluate() => ((MountHealthService)Session.Health).Evaluate();

    private static HealthCheckResult Check(MountHealth health, string name) => health.Checks.Single(c => c.Name == name);

    [Fact]
    public void A_slot_not_configured_is_grey()
    {
        var health = ((MountHealthService)_slots[3].Health).Evaluate();

        (health.Slot, health.Overall, health.Reason).ShouldBe((3, OverallHealth.Grey, "Not configured"));
    }

    [Fact]
    public void A_connected_simulator_has_every_check_and_comes_to_green()
    {
        // This is about every check being there and reading something, not about how fast this computer is: one busy
        // with other tests polls a 20 ms mount late, is rightly amber, and then needs 30 clean seconds for green.
        // HealthChecks' own tests judge the limits.
        _h.Configure(1, s => s with
        {
            Health = new HealthSettings
            {
                FreshnessAmberIntervals = 500, FreshnessRedSeconds = 60,
                PollRateAmberPercent = 2, PollRateRedPercent = 1,
                RoundTripAmberFactor = 1000, RoundTripRedFactor = 2000,
                LinkErrorsAmber = 50, LinkErrorsRed = 100
            }
        });
        Session.Connect(1);

        MountHealth health = null!;
        // What held it back, for the message if it never comes.
        var seen = new SortedDictionary<string, string>();
        try
        {
            SessionHarness.Until(
                () =>
                {
                    health = Evaluate();
                    foreach (var c in health.Checks.Where(c => c.Status is HealthStatus.Warning or HealthStatus.Error))
                        seen[c.Name] = $"{c.Status} {c.Value:0.#} {c.Unit}";
                    return health.Overall == OverallHealth.Green
                           && Check(health, HealthCheckNames.PollRate).Value is not null;
                },
                "green with the polls measured", 60);
        }
        catch (TimeoutException e)
        {
            throw new TimeoutException(
                $"{e.Message}: {health.Overall}, {health.Reason}; held back by "
                + string.Join(", ", seen.Select(x => $"{x.Key} {x.Value}")));
        }

        health.Checks.Select(c => c.Name).Order().ShouldBe(HealthCheckNames.All.Order());
        health.Reason.ShouldBe("OK \u00b7 1 client");
        Check(health, HealthCheckNames.Limits).Value.ShouldNotBeNull();
        Check(health, HealthCheckNames.PollRate).Value.ShouldNotBeNull();
        Check(health, HealthCheckNames.RoundTrip).Value.ShouldNotBeNull();
    }

    // The test above widens the thresholds, so this one holds the defaults to a simulated mount that answers on time.
    // Everything that does not depend on this computer's speed is read from the connected simulator as the server
    // reads it; the timings are those of a mount polled when asked and answering as its transport expects, counted by
    // the link's own five-minute window on a clock the test moves.
    [Fact]
    public void A_simulator_answering_on_time_is_green_on_the_default_thresholds()
    {
        var services = _h.Services with { Alerts = _alerts };
        _h.Settings.GetSlot(1).Health.ShouldBe(new HealthSettings());
        Session.Connect(1);
        SessionHarness.Until(() => SlotHealthSource.Read(Session, services).LimitMargin is not null, "a position");

        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var connected = time.GetUtcNow().UtcDateTime;
        var window = new LinkWindowRecorder(time.GetTimestamp, time.TimestampFrequency);
        HealthInputs OnTime()
        {
            var read = SlotHealthSource.Read(Session, services);
            var interval = read.PollInterval.TotalMilliseconds;
            return read with
            {
                // A computer busy with other tests can miss replies enough to call the link poor.
                Link = Core.Domain.LinkState.Connected,
                ConnectedSinceUtc = connected, SampleAge = read.PollInterval / 2,
                Polls = new PollTiming(interval, interval), Window = window.Snapshot(read.Window!.ExpectedRoundTrip)
            };
        }
        using var health = new MountHealthService(1, OnTime, time, services.HealthText);

        // Past the 30 s a better colour waits, and past the ten minutes in which the usual round trip is found.
        var worst = new SortedDictionary<string, string>();
        MountHealth found = null!;
        for (var second = 0; second < 11 * 60; second++)
        {
            var read = SlotHealthSource.Read(Session, services);
            var trip = read.Window!.ExpectedRoundTrip;
            for (var poll = 0; poll < (int)(1000 / read.PollInterval.TotalMilliseconds); poll++)
            {
                // A poll of two questions, one for each axis.
                for (var question = 0; question < 2; question++)
                {
                    window.Request(Lane.Normal, null);
                    window.RoundTrip(trip);
                }
                window.Poll(trip * 2);
            }
            time.Advance(TimeSpan.FromSeconds(1));
            found = health.Evaluate();
            foreach (var c in found.Checks.Where(c => c.Status is HealthStatus.Warning or HealthStatus.Error))
                worst[c.Name] = $"{c.Status} {c.Value:0.#} {c.Unit} at {second} s";
        }

        worst.ShouldBeEmpty();
        found.Overall.ShouldBe(OverallHealth.Green);
        health.History.ShouldAllBe(h => h.Overall == OverallHealth.Green);
        found.Checks.Select(c => c.Name).Order().ShouldBe(HealthCheckNames.All.Order());
        // Each of the timed checks read a figure, and so was judged by its default.
        foreach (var name in new[]
                 {
                     HealthCheckNames.Freshness, HealthCheckNames.PollRate, HealthCheckNames.RoundTrip,
                     HealthCheckNames.LinkErrors, HealthCheckNames.Limits
                 })
            (name, Check(found, name).Status, Check(found, name).Value is not null).ShouldBe((name, HealthStatus.Ok, true));
    }

    [Fact]
    public void A_disconnection_is_grey_and_a_failed_connection_red()
    {
        Session.Connect(1);
        Evaluate();
        Session.Disconnect(1);

        var away = Evaluate();
        (away.Overall, away.Reason).ShouldBe((OverallHealth.Grey, "Not connected"));

        var factory = new Unplugged(_h) { Gone = true };
        using var broken = new MountSession(1, _h.Services with { Drivers = [factory] });
        Should.Throw<Exception>(() => broken.Connect(1));
        var health = ((MountHealthService)broken.Health).Evaluate();

        (health.Overall, health.Reason).ShouldBe((OverallHealth.Red, "Red: disconnected by a fault"));
    }

    [Fact]
    public async Task A_mount_going_while_it_is_evaluated_throws_nothing()
    {
        for (var i = 0; i < 10; i++)
        {
            Session.Connect(1);
            var going = Session.DisconnectAsync(1);
            while (!going.IsCompleted) Evaluate();
            await going;
        }

        Evaluate().Overall.ShouldBe(OverallHealth.Grey);
        Session.Health.History.ShouldNotContain(h => h.Overall == OverallHealth.Red);
    }

    [Fact]
    public async Task A_sleeping_slot_keeps_its_health_and_wakes_without_going_red()
    {
        // This is about sleep, not about how fast this computer is: one busy with other tests polls late, is rightly
        // amber on the usual thresholds, and then needs 30 clean seconds for green. The checks that time the polls are
        // widened for that. A position is still old after a second, far less than the sleep below, and is still too
        // old at the usual age: a slot that did not keep its health asleep would lose its green all the same.
        _h.Configure(1, s => s with
        {
            Health = new HealthSettings
            {
                FreshnessAmberIntervals = 20,
                PollRateAmberPercent = 2, PollRateRedPercent = 1,
                RoundTripAmberFactor = 1000, RoundTripRedFactor = 2000,
                LinkErrorsAmber = 50, LinkErrorsRed = 100
            }
        });
        Session.Connect(1);
        SessionHarness.Until(() => Evaluate().Overall == OverallHealth.Green, "green", 120);

        Session.Suspend();
        await Task.Delay(2500);
        Evaluate().Overall.ShouldBe(OverallHealth.Green);
        var waking = Session.ResumeAsync();
        while (!waking.IsCompleted) Evaluate().Overall.ShouldNotBe(OverallHealth.Red);
        await waking;

        Evaluate().Overall.ShouldNotBe(OverallHealth.Red);
    }

    [Fact]
    public void A_slot_with_no_site_fails_the_configuration_check()
    {
        Session.Connect(1);
        _h.Configure(1, s => s with { Site = null });

        var check = Check(Evaluate(), HealthCheckNames.Configuration);

        (check.Status, check.Explanation).ShouldBe((HealthStatus.Error, "there is no site"));
    }

    [Theory]
    [InlineData("COM77", "COM5", false)]  // the adapter has moved from its saved port
    [InlineData("COM5", null, false)]     // not found, but there is a port of the saved name, which would be used
    [InlineData("COM77", null, true)]
    [InlineData(null, null, true)]        // an adapter alone, unplugged
    [InlineData(null, "COM5", false)]
    public void A_USB_adapter_is_looked_for_where_a_connection_would_look(string? saved, string? now, bool missing)
    {
        var factory = new Unplugged(_h);
        _h.Configure(1, s => s with
        {
            Transport = new TransportSettings
            {
                Kind = TransportKind.Serial, FallbackPort = saved, Usb = new UsbAdapter(0x0403, 0x6001, "A10KXYZA")
            }
        });
        using var session = new MountSession(1,
            _h.Services with { Drivers = [factory], SerialPorts = () => ["COM5"], AdapterPort = _ => now });
        session.Connect(1);

        var health = ((MountHealthService)session.Health).Evaluate();

        (Check(health, HealthCheckNames.Configuration).Explanation == "the serial port is not there").ShouldBe(missing);
    }

    [Fact]
    public void The_overview_and_the_log_name_the_port_the_adapter_is_on_now()
    {
        var factory = new Unplugged(_h);
        _h.Configure(1, s => s with
        {
            Transport = new TransportSettings
            {
                Kind = TransportKind.Serial, FallbackPort = "COM77", Usb = new UsbAdapter(0x0403, 0x6001, "A10KXYZA")
            }
        });
        using var slots = new SlotManager(_h.Services with { Drivers = [factory], AdapterPort = _ => "COM5" });

        slots[1].Connect(1);

        new SlotDirectory(slots, _h.Settings).Overview()[0].Port.ShouldBe("COM5");
        _h.Monitor.Records.ShouldContain(r => r.Method == "set_Port" && r.Message.Contains("COM5"));
    }

    [Fact]
    public void A_saved_serial_port_that_is_not_there_fails_the_configuration_check()
    {
        var factory = new Unplugged(_h);
        _h.Configure(1, s => s with
        {
            Transport = new TransportSettings { Kind = TransportKind.Serial, FallbackPort = "COM77" }
        });
        using var session = new MountSession(1, _h.Services with { Drivers = [factory], SerialPorts = () => ["COM1"] });
        session.Connect(1);

        var health = ((MountHealthService)session.Health).Evaluate();

        Check(health, HealthCheckNames.Configuration).Explanation.ShouldBe("the serial port is not there");
    }

    [Fact]
    public void The_overview_carries_health_open_alerts_polls_and_clients()
    {
        var directory = new SlotDirectory(_slots, _h.Settings);
        Session.Connect(MountPanel.Client);
        Session.Connect(7);
        _alerts.Raise(AlertCatalog.Phd(1), AlertSeverity.Warning, 1, "PHD2", "lost");
        _alerts.Raise(AlertCatalog.SiteNone(1), AlertSeverity.Warning, 1, "Settings", "none");
        _alerts.Raise(AlertCatalog.Woke(1), AlertSeverity.Info, 1, "Link", "woke");
        _alerts.Raise(AlertCatalog.Phd(2), AlertSeverity.Warning, 2, "PHD2", "other");
        SessionHarness.Until(() => directory.Overview()[0].PollAchievedMs is not null, "the polls", 30);
        Evaluate();

        var row = directory.Overview()[0];

        row.OpenAlerts.ShouldBe(2);
        row.ComClients.ShouldBe(1);
        row.PollTargetMs.ShouldNotBeNull().ShouldBe(50, 0.001);
        row.PollStatus.ShouldBe(Check(row.Health!, HealthCheckNames.PollRate).Status);
        var detail = directory.Health(1);
        detail.Current.Checks.ShouldNotBeEmpty();
        detail.History.ShouldNotBeEmpty();
    }

    [Fact]
    public void Evaluating_asks_the_mount_nothing()
    {
        Session.Connect(1);
        // With polling ended, whatever is sent is sent by the evaluating.
        Session.Mount.State.Dispose();
        long Sent() => Session.Mount.Link.Window!.Requests;
        // What the evaluating sent is counted between two questions put through the link: each is answered when all
        // that the link was given before it has been sent, so nothing is waited for to see that nothing more comes.
        // Ending the polling waits only so long for a poll under way, and a poll thread that a busy computer kept from
        // running may send that one poll afterwards. It can do so once, and so spoil one go: there are two.
        var more = 0L;
        for (var go = 1; go <= 2; go++)
        {
            SessionHarness.AskThrough(Session.Mount);
            var before = Sent();

            for (var i = 0; i < 50; i++) Evaluate();

            var asked = SessionHarness.AskThrough(Session.Mount);
            more = Sent() - before - asked;
            if (more == 0) break;
        }

        more.ShouldBe(0);
    }

    [Fact]
    public void Evaluating_raises_no_alert()
    {
        Session.Connect(1);
        // Something for the health to find fault with: a mount with no site.
        _h.Configure(1, s => s with { Site = null });
        List<(string, int)> Listed() => [.. _alerts.All().Select(a => (a.Key, a.Count))];
        var before = Listed();

        for (var i = 0; i < 5; i++)
            Check(Evaluate(), HealthCheckNames.Configuration).Status.ShouldBe(HealthStatus.Error);

        // Nothing new, and nothing counted again.
        Listed().ShouldBe(before);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("it-IT")]
    [InlineData("zh-CN")]
    public void Every_word_of_health_is_there_in_every_language(string language)
    {
        var english = new HealthText(() => "en-US");
        var text = new HealthText(() => language);
        foreach (var key in HealthText.Keys)
        {
            var said = text.Format(key, 3.0);
            said.ShouldNotBe(key, key);
            if (language != "en-US" && !said.Contains('3')) said.ShouldNotBe(english.Format(key, 3.0), key);
        }
    }
}
