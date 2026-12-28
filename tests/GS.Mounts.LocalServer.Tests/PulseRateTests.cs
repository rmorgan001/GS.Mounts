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
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The Move card's guide pulses: ten per mount, each a rate in degrees a second with a duration and an interval.
/// A held button repeats the pulse.
/// </summary>
public sealed class PulseRateTests : IDisposable
{
    private static readonly double Sidereal = TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600;

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    private static GuidePulse[] Rows(Func<int, GuidePulse, GuidePulse> change) =>
        [.. SlotSettings.DefaultGuidePulses.Select((row, i) => change(i, row))];

    // A connected, tracking mount whose first pulse row is short enough to watch.
    private MountDashboardViewModel Tracking(int duration = 100, int interval = 100)
    {
        _h.Configure(1, s => s with
        {
            GuidePulses = Rows((i, row) => i == 0 ? new GuidePulse(0.01, duration, interval) : row)
        });
        var (panel, meddle) = MeddledPanel.Around(Directory.Panel(1));
        meddle.Before = (method, _) =>
        {
            if (method == nameof(IMountPanel.PulseGuide)) Interlocked.Increment(ref _asked);
        };
        var view = new MountDashboardViewModel(panel);
        view.ConnectCommand.Execute(null);
        view.ToggleTrackingCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    // The pulses the page has asked its mount for, counted as it asks. It asks for none once its repeating has ended,
    // so the count is then the whole of them, however late this computer is in writing a pulse down.
    private int _asked;

    private int Asked => Volatile.Read(ref _asked);

    private PulseEntry[] Sent => [.. _h.Monitor.Pulses];

    private PulseEntry[] Wait(int count)
    {
        SessionHarness.Until(() => Sent.Length >= count, $"{count} pulses");
        return Sent;
    }

    // ---- The settings ----------------------------------------------------------------------------------

    [Fact]
    public void A_mount_starts_with_the_move_rates_each_for_a_second_a_second_apart() =>
        new SlotSettings { Slot = 1 }.GuidePulses.ShouldBe(
            SlotSettings.DefaultMoveRates.Select(rate => new GuidePulse(rate, 1000, 1000)));

    [Theory]
    [InlineData(0, 1000, 1000, "Pulse rates must be above 0 and at most 20 degrees a second")]
    [InlineData(20.1, 1000, 1000, "Pulse rates must be above 0 and at most 20 degrees a second")]
    [InlineData(1, 0, 1000, "A pulse lasts 1 to 30000 ms")]
    [InlineData(1, 30001, 1000, "A pulse lasts 1 to 30000 ms")]
    [InlineData(1, 1000, -1, "The interval between pulses is 0 to 60000 ms")]
    [InlineData(1, 1000, 60001, "The interval between pulses is 0 to 60000 ms")]
    public void A_row_that_cannot_be_used_is_refused(double rate, int duration, int interval, string message) =>
        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with
        {
            GuidePulses = Rows((i, row) => i == 3 ? new GuidePulse(rate, duration, interval) : row)
        })).Message.ShouldBe(message);

    [Fact]
    public void There_are_ten() =>
        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with
        {
            GuidePulses = [.. SlotSettings.DefaultGuidePulses.Take(9)]
        })).Message.ShouldBe("Ten guide pulses are needed");

    [Fact]
    public void They_are_kept_in_the_file()
    {
        var rows = Rows((i, _) => new GuidePulse(0.001 * (i + 1), 100 + i, 200 + i));
        var folder = Path.Combine(Path.GetTempPath(), "gsm-" + Guid.NewGuid().ToString("N"));
        try
        {
            new SettingsService(folder, _h.Services.Drivers).UpdateSlot(2, s => s with { GuidePulses = rows });

            new SettingsService(folder, _h.Services.Drivers).GetSlot(2).GuidePulses.ShouldBe(rows);
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    // ---- The setup page --------------------------------------------------------------------------------

    [Fact]
    public void Setup_shows_ten_rows_and_saves_changes()
    {
        var view = Setup();
        view.PulseRows.Count.ShouldBe(10);
        (view.PulseRows[6].Rate, view.PulseRows[6].Duration, view.PulseRows[6].Interval)
            .ShouldBe(("1", "1000", "1000"));

        view.PulseRows[0].Rate = "5";
        view.PulseRows[0].Duration = "250";
        view.PulseRows[0].Interval = "0";

        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).GuidePulses[0].ShouldBe(new GuidePulse(5, 250, 0));
        _h.Settings.GetSlot(1).MoveRates.ShouldBe(SlotSettings.DefaultMoveRates);
    }

    [Theory]
    [InlineData("", "1000", "1000")]
    [InlineData("1", "1.5", "1000")]
    [InlineData("1", "1000", "soon")]
    public void Setup_refuses_a_box_that_is_not_a_number(string rate, string duration, string interval)
    {
        var view = Setup();
        (view.PulseRows[2].Rate, view.PulseRows[2].Duration, view.PulseRows[2].Interval) =
            (rate, duration, interval);

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("3");
        _h.Settings.GetSlot(1).GuidePulses.ShouldBe(SlotSettings.DefaultGuidePulses);
    }

    // ---- One pulse -------------------------------------------------------------------------------------

    [Fact]
    public void Unless_a_row_is_chosen_a_pulse_is_a_second_at_the_mounts_guide_rate()
    {
        var view = Tracking();
        view.PulseChoice.ShouldBe(0);
        view.PulseTiming.ShouldBe((1000, 1000));

        view.PulseOnce(GuideDirection.North);

        var pulse = Wait(1)[0];
        pulse.RequestedMilliseconds.ShouldBe(1000);
        Math.Abs(pulse.RateDegreesPerSecond).ShouldBe(Sidereal / 2, 1e-9);
    }

    [Fact]
    public void A_chosen_row_gives_the_rate_and_duration_and_leaves_the_guide_rate_alone()
    {
        var view = Tracking(duration: 150, interval: 70);
        view.PulseChoice = 1;
        view.PulseTiming.ShouldBe((150, 70));

        view.PulseOnce(GuideDirection.North);

        var pulse = Wait(1)[0];
        pulse.RequestedMilliseconds.ShouldBe(150);
        Math.Abs(pulse.RateDegreesPerSecond).ShouldBe(0.01, 1e-9);
        // What ASCOM clients guide at.
        _h.Slots[1].Mount.Layer.GuideRateDeclination.ShouldBe(Sidereal / 2, 1e-9);
    }

    // ---- A held button ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_press_let_go_at_once_sends_one_pulse()
    {
        var view = Tracking();
        view.PulseChoice = 1;

        var repeating = view.StartPulses(GuideDirection.North);
        view.StopPulses(GuideDirection.North);
        await repeating.WaitAsync(TimeSpan.FromSeconds(30));

        Asked.ShouldBe(1);
        // And it reached the mount.
        Wait(1).Length.ShouldBe(1);
    }

    [Fact]
    public async Task A_held_button_repeats_after_each_pulse_and_its_interval_until_let_go()
    {
        var view = Tracking(duration: 100, interval: 200);
        view.PulseChoice = 1;

        var repeating = view.StartPulses(GuideDirection.East);
        var pulses = Wait(3);
        view.StopPulses(GuideDirection.East);
        var letGo = Asked;
        await repeating.WaitAsync(TimeSpan.FromSeconds(30));

        // One that was on its way as the button came up may still go, and none after it.
        Asked.ShouldBeLessThanOrEqualTo(letGo + 1);
        view.ErrorMessage.ShouldBeNull();
        for (var i = 1; i < 3; i++)
            (pulses[i].Utc - pulses[i - 1].Utc).TotalMilliseconds.ShouldBeGreaterThan(270);
    }

    [Theory]
    [InlineData("abort")]
    [InlineData("leave")]
    public async Task Stopping_or_leaving_the_page_ends_the_repeating(string how)
    {
        var view = Tracking();
        view.PulseChoice = 1;
        var repeating = view.StartPulses(GuideDirection.North);
        Wait(2);

        if (how == "abort") view.AbortCommand.Execute(null);
        else await view.ReleaseMoves();
        var stopped = Asked;

        await repeating.WaitAsync(TimeSpan.FromSeconds(30));
        Asked.ShouldBeLessThanOrEqualTo(stopped + 1);
    }

    // Such as tracking turned off by an application. A stop ends the repeating without being refused.
    [Fact]
    public async Task A_refused_pulse_ends_the_repeating_and_says_why()
    {
        var view = Tracking();
        view.PulseChoice = 1;
        var repeating = view.StartPulses(GuideDirection.North);
        Wait(1);

        _h.Slots[1].Command(layer => layer.Tracking = false);

        await repeating.WaitAsync(TimeSpan.FromSeconds(30));
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("tracking");
    }

    // ---- The pages -------------------------------------------------------------------------------------

    [Fact]
    public async Task The_move_card_lists_degrees_and_setup_has_the_chart()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var dashboard = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));
        var setup = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var list = Regex.Match(dashboard, "<select[^>]*class=\"pulse-rate\"[^>]*>(.*?)</select>",
            RegexOptions.Singleline).Groups[1].Value;
        Regex.Matches(list, "<option").Count.ShouldBe(11);
        list.ShouldContain("Mount setting");
        list.ShouldContain("4 °/s");
        list.ShouldNotContain("%");
        dashboard.ShouldContain("1000 ms, 1000 ms apart");
        // The headings promise no one length of pulse, and no share of the sidereal rate.
        Regex.IsMatch(dashboard, "<h3[^>]*>Guide pulse</h3>").ShouldBeTrue("the Move card's heading");

        var chart = Regex.Match(setup, "<table class=\"pulse-chart\">(.*?)</table>", RegexOptions.Singleline)
            .Groups[1].Value;
        foreach (var heading in new[] { "Rate (°/s)", "Duration (ms)", "Interval (ms)" })
            chart.ShouldContain(heading);
        Regex.Matches(chart, "<input").Count.ShouldBe(30);
        Regex.IsMatch(setup, "<h3[^>]*>Pulse rates</h3>").ShouldBeTrue("the chart's heading");
    }
}
