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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Charts and Snap buttons, their windows, and what the charts gather and draw.</summary>
public sealed class ChartsAndSnapPageTests : IDisposable
{
    private sealed class Time : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly SessionHarness _h = new();
    private readonly Time _time = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private MountPanel Panel() => new(_h.Slots[1], _h.Settings, new PulseHistory(), monitor: _h.Monitor);

    // ---- The pages --------------------------------------------------------------------------------------

    private static string Bar(string page) => Regex.Match(
        page, "<div class=\"bar toolbar\">.*?</nav>\\s*</div>", RegexOptions.Singleline).Value;

    private static string Selected(string page) =>
        Regex.Match(Bar(page), "<a class=\"selected\"[^>]*>([^<]+)</a>").Groups[1].Value;

    [Fact]
    public async Task The_connect_bar_has_the_clients_beside_the_button_then_the_tabs_and_no_control()
    {
        _h.Slots[1].Connect(1);

        var bar = Bar(await Page("/mount/1"));

        Regex.IsMatch(bar, "<span class=\"client-badge\"[^>]*aria-label=\"Clients: 1\"[^>]*>1</span>\\s*</span>\\s*<nav").ShouldBeTrue(bar);
        Regex.Matches(bar, "<a [^>]*>([^<]+)</a>").Select(m => m.Groups[1].Value)
            .ShouldBe(["Main", "Chart", "Snap", "3D", "Polar", "Setup", "Stats"]);
        bar.ShouldNotContain("Control");
    }

    [Theory]
    [InlineData("/mount/1", "Main", true, false, false, false, false)]
    [InlineData("/mount/1?tab=nonsense", "Main", true, false, false, false, false)]
    [InlineData("/mount/1?tab=charts", "Chart", false, true, false, false, false)]
    [InlineData("/mount/1?tab=snap", "Snap", false, false, true, false, false)]
    [InlineData("/mount/1?tab=model", "3D", false, false, false, true, false)]
    [InlineData("/mount/1?tab=stats", "Stats", false, false, false, false, true)]
    public async Task Each_tab_shows_its_own_cards(
        string path, string name, bool main, bool charts, bool snap, bool model, bool stats)
    {
        _h.Slots[1].Connect(1);

        var page = await Page(path);

        Selected(page).ShouldBe(name);
        page.Contains("class=\"card-actions").ShouldBe(main, "actions");
        page.Contains("class=\"move\"").ShouldBe(main, "hand control");
        page.Contains("class=\"model3d-card").ShouldBe(main || model, "3D model");
        page.Contains("class=\"charts-card").ShouldBe(charts, "charts");
        page.Contains("class=\"snap-card").ShouldBe(snap, "snap");
        page.Contains("Communications Statistics").ShouldBe(stats, "statistics");
    }

    private static string[] Offered(string page) =>
        [.. Regex.Matches(Bar(page), "<a [^>]*>([^<]+)</a>").Select(m => m.Groups[1].Value)];

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/setup")]
    [InlineData("/mount/1?tab=charts")]
    [InlineData("/mount/1?tab=model")]
    [InlineData("/mount/1?tab=stats")]
    public async Task A_mount_not_connected_offers_only_its_setup(string path)
    {
        var page = await Page(path);

        Offered(page).ShouldBe(["Setup"]);
        foreach (var card in new[] { "charts-card", "snap-card", "model3d-card", "card-actions", "statistics" })
            page.ShouldNotContain($"class=\"{card}");
    }

    [Fact]
    public async Task A_mount_connected_by_an_application_offers_every_tab()
    {
        _h.Slots[1].Connect(1);

        Offered(await Page("/mount/1/setup")).Length.ShouldBe(7);
    }

    [Fact]
    public async Task The_setup_page_has_the_bar_with_Setup_chosen()
    {
        var page = await Page("/mount/1/setup");

        Selected(page).ShouldBe("Setup");
        Bar(page).ShouldContain(">Connect<");
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/setup")]
    public async Task The_setup_page_is_topped_as_the_mount_s_other_pages_are(string path)
    {
        _h.Slots[1].Connect(1);

        var page = await Page(path);

        var top = Regex.Match(page, "<div class=\"dash-head\">(.*?)<div class=\"bar toolbar\">",
            RegexOptions.Singleline).Groups[1].Value;
        foreach (var words in new[] { "class=\"cp-rows\"", "At home" })
            top.ShouldContain(words);
        var header = Regex.Match(page, "<header.*?</header>", RegexOptions.Singleline).Value;
        foreach (var words in new[] { "GS Mount 1", "brand-version" })
            header.ShouldContain(words);
    }

    [Theory]
    [InlineData(false, "Connect")]
    [InlineData(true, "Disconnect")]
    public async Task Connecting_and_disconnecting_ask_first(bool connected, string label)
    {
        if (connected) new SlotDirectory(_h.Slots, _h.Settings).Panel(1).Connect();
        _h.Configure(1, s => s with { HomeWarning = false });

        var page = await Page("/mount/1");

        // A button that asks is the one with this class.
        Bar(page).ShouldContain($"class=\"asks\"");
        Bar(page).ShouldContain($">{label}<");
    }

    [Fact]
    public async Task A_setup_page_an_application_is_waiting_for_has_no_bar() =>
        (await Page($"/mount/1/setup?session={Guid.NewGuid()}")).ShouldNotContain("mount-tabs");

    [Fact]
    public async Task The_charts_window_has_the_plot_in_front_and_every_option_behind()
    {
        var page = await Page("/mount/1/charts");

        var back = page.IndexOf("class=\"face back\"", StringComparison.Ordinal);
        var front = page[page.IndexOf("class=\"face front\"", StringComparison.Ordinal)..back];
        foreach (var words in new[] { "Plot", "Pulses", "Start", "Pause", "Clear", "Fit", "Axis 1", "Axis 2", "<svg" })
            front.ShouldContain(words);
        front.ShouldNotContain("type=\"checkbox\"");
        var options = page[back..];
        foreach (var words in new[]
                 {
                     "Zero based", "Normalise", "Seconds shown", "Maximum points", "Write points to the log",
                     "Ra duration", "Ra rejections", "Ra PHD2", "Dec duration", "Dec rejections", "Dec PHD2",
                     "PHD2 host", "PHD2 port", "Dec backlash", "Reset to defaults"
                 })
            options.ShouldContain(words);
        Regex.IsMatch(page, "<div class=\"face back\"[^>]*inert").ShouldBeTrue();
    }

    [Fact]
    public async Task The_pulse_chart_shows_when_chosen()
    {
        _h.Settings.UpdateSlot(1, s => s with { Charts = new ChartSettings { Showing = ChartKind.Pulses } });

        var page = await Page("/mount/1/charts");

        var legend = Regex.Match(page, "<ul class=\"chart-legend\">.*?</ul>", RegexOptions.Singleline).Value;
        legend.ShouldContain("Ra duration");
        legend.ShouldContain("Dec rejections");
        legend.ShouldNotContain("PHD2");
    }

    [Fact]
    public async Task The_snap_window_has_both_ports_in_front_and_their_settings_behind()
    {
        _h.Slots[1].Connect(MountPanel.Client);

        var page = await Page("/mount/1/snap");

        var back = page.IndexOf("class=\"face back\"", StringComparison.Ordinal);
        var front = page[page.IndexOf("class=\"face front\"", StringComparison.Ordinal)..back];
        front.ShouldContain("Snap port 1");
        front.ShouldContain("Snap port 2");
        front.ShouldContain("0 of 1 taken");
        front.ShouldNotContain("<input");
        var options = page[back..];
        foreach (var words in new[]
                 {
                     "Timer (seconds)", "Loops", "Delay (seconds)", "Dither with PHD2", "Dither every", "PHD2 host",
                     "Dither pixels", "Settle pixels", "Settle seconds", "Timeout seconds"
                 })
            options.ShouldContain(words);
    }

    [Fact]
    public async Task A_mount_not_connected_cannot_start_a_snap()
    {
        var page = await Page("/mount/1/snap");

        page.ShouldContain("Not connected: connect the mount");
        Regex.Matches(page, "<button [^>]*class=\"go start-snap\"[^>]*disabled").Count.ShouldBe(2);
    }

    // ---- What the charts gather ------------------------------------------------------------------------

    private MountPanelState State(params PulseEntry[] pulses) =>
        Panel().Read() with { Pulses = pulses };

    private PulseEntry Pulse(Axis axis, int milliseconds, double rate = 0.002, bool rejected = false) =>
        new(1, axis, _time.Now.UtcDateTime, milliseconds, milliseconds + 2, rate, rejected);

    private static ChartLine Line(ChartView view, string key) => view.Lines.Single(l => l.Key == key);

    [Fact]
    public void The_pulse_chart_takes_only_what_arrives_after_Start()
    {
        var data = new ChartsViewModel(_time);
        var chosen = new ChartSettings();
        var old = Pulse(Axis.Axis1, 100);
        data.StartStop(ChartKind.Pulses, State(old), PhdState.Off);
        var ra = Pulse(Axis.Axis1, 1000);
        var dec = Pulse(Axis.Axis2, 500, -0.002);
        var refused = Pulse(Axis.Axis2, 200, rejected: true);

        data.Sample(State(old, ra, dec, refused), PhdState.Off, chosen);
        data.Sample(State(old, ra, dec, refused), PhdState.Off, chosen);
        var view = data.PulseView(chosen.Pulses);

        // 1 s at 0.002 degrees a second is 7.2 arc seconds, drawn upside down as GSServer draws it.
        Line(view, "ChartRaDuration").Points.ShouldHaveSingleItem().Value.ShouldBe(-7.2, 1e-9);
        Line(view, "ChartDecDuration").Points.ShouldHaveSingleItem().Value.ShouldBe(3.6, 1e-9);
        Line(view, "ChartDecRejected").Points.ShouldHaveSingleItem();
        Line(view, "ChartRaDuration").Latest.ShouldBe("-7.2 (+2.0 ms)");
        (view.Top, view.Bottom).ShouldBe((-view.Bottom, -view.Top));
    }

    [Theory]
    [InlineData(PulseUnit.Milliseconds, false, -1000)]
    [InlineData(PulseUnit.Milliseconds, true, 1000)]
    public void The_scale_and_invert_apply_to_what_is_already_there(PulseUnit unit, bool invert, double expected)
    {
        var data = new ChartsViewModel(_time);
        data.StartStop(ChartKind.Pulses, State(), PhdState.Off);
        data.Sample(State(Pulse(Axis.Axis1, 1000)), PhdState.Off, new ChartSettings());
        var chosen = new PulseChartSettings { Scale = unit };

        var view = data.PulseView(chosen with { RaDuration = chosen.RaDuration with { Invert = invert } });

        Line(view, "ChartRaDuration").Points[0].Value.ShouldBe(expected);
    }

    [Fact]
    public void A_paused_chart_leaves_out_what_arrives_meanwhile()
    {
        var data = new ChartsViewModel(_time);
        var chosen = new ChartSettings();
        data.StartStop(ChartKind.Pulses, State(), PhdState.Off);
        var first = Pulse(Axis.Axis1, 100);
        data.Sample(State(first), PhdState.Off, chosen);
        data.PauseResume(ChartKind.Pulses, State(first), PhdState.Off);
        var during = Pulse(Axis.Axis1, 200);
        data.Sample(State(first, during), PhdState.Off, chosen);

        data.PauseResume(ChartKind.Pulses, State(first, during), PhdState.Off);
        data.Sample(State(first, during), PhdState.Off, chosen);

        Line(data.PulseView(chosen.Pulses), "ChartRaDuration").Points.Count.ShouldBe(1);
    }

    [Fact]
    public void Each_line_keeps_as_many_points_as_chosen()
    {
        var data = new ChartsViewModel(_time);
        var chosen = new ChartSettings { Pulses = new PulseChartSettings { MaxPoints = 500 } };
        data.StartStop(ChartKind.Pulses, State(), PhdState.Off);
        var many = Enumerable.Range(0, 510).Select(_ => Pulse(Axis.Axis1, 100))
            .Append(Pulse(Axis.Axis2, 100)).ToArray();

        data.Sample(State(many), PhdState.Off, chosen);

        var view = data.PulseView(chosen.Pulses);
        Line(view, "ChartRaDuration").Points.Count.ShouldBe(500);
        Line(view, "ChartDecDuration").Points.Count.ShouldBe(1);
    }

    [Fact]
    public void PHD2_s_error_is_drawn_with_right_ascension_turned_over()
    {
        var data = new ChartsViewModel(_time);
        var chosen = new ChartSettings();
        data.StartStop(ChartKind.Pulses, State(), PhdState.Off);
        var phd = new PhdState(PhdLink.Connected, null, [new PhdStep(1, _time.Now.UtcDateTime, 1.5, -0.5)]);

        data.Sample(State(), phd, chosen);
        data.Sample(State(), phd, chosen);

        var view = data.PulseView(chosen.Pulses);
        Line(view, "ChartRaPhd").Points.ShouldHaveSingleItem().Value.ShouldBe(-1.5);
        Line(view, "ChartDecPhd").Points.ShouldHaveSingleItem().Value.ShouldBe(-0.5);
    }

    [Theory]
    [InlineData(51.5)]
    [InlineData(-33)]
    public void A_normalised_plot_of_a_tracking_mount_stays_level(double latitude)
    {
        _h.Configure(1, s => s with { Site = new ObservingSite(latitude, 0, 0) });
        _h.Slots[1].Connect(MountPanel.Client);
        var panel = Panel();
        panel.SetTracking(true);
        var data = new ChartsViewModel();
        var chosen = new ChartSettings();
        SessionHarness.Until(() => panel.Read().Snapshot is { Tracking: true }, "tracking");
        data.StartStop(ChartKind.Plot, panel.Read(), PhdState.Off);

        var until = DateTime.UtcNow.AddSeconds(1.5);
        SessionHarness.Until(() =>
        {
            data.Sample(panel.Read(), PhdState.Off, chosen);
            return DateTime.UtcNow > until;
        }, "samples");

        double Spread(PlotSettings plot)
        {
            var points = Line(data.PlotView(plot), "Axis1").Points;
            points.Count.ShouldBeGreaterThan(10);
            return points.Max(p => p.Value) - points.Min(p => p.Value);
        }
        // About 22 arc seconds of tracking, which normalising takes out.
        Spread(chosen.Plot with { Normalise = false }).ShouldBeGreaterThan(15);
        Spread(chosen.Plot).ShouldBeLessThan(3);
    }

    [Fact]
    public void Normalising_takes_out_the_mount_s_own_rate_and_what_it_tracked_while_the_plot_was_held()
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var connected = Panel().Read();
        var start = _time.Now;
        var data = new ChartsViewModel(_time);
        var chosen = new ChartSettings();
        // A mount in the north tracking at a rate of its own, which is how fast axis 1 turns.
        MountPanelState At(int seconds)
        {
            _time.Now = start.AddSeconds(seconds);
            return connected with
            {
                Latitude = 51.5,
                Scales = connected.Scales! with { BaseRates = new BaseTrackingRates(Sidereal: 12) },
                Snapshot = connected.Snapshot! with
                {
                    Version = seconds + 1, SampleUtc = _time.Now.UtcDateTime, Tracking = true,
                    TrackingRate = TrackingRate.Sidereal, Slew = SlewState.None,
                    Axis1 = connected.Snapshot.Axis1 with { Degrees = seconds * 12.0 / 3600 }
                }
            };
        }
        data.StartStop(ChartKind.Plot, At(0), PhdState.Off);
        data.Sample(At(0), PhdState.Off, chosen);
        data.PauseResume(ChartKind.Plot, At(1), PhdState.Off);
        data.Sample(At(10), PhdState.Off, chosen);
        data.PauseResume(ChartKind.Plot, At(11), PhdState.Off);

        data.Sample(At(12), PhdState.Off, chosen);

        var points = Line(data.PlotView(chosen.Plot), "Axis1").Points;
        points.Count.ShouldBe(2);
        points[1].Value.ShouldBe(points[0].Value, 1e-6);
    }

    [Theory]
    [InlineData(PulseUnit.Milliseconds)]
    [InlineData(PulseUnit.Steps)]
    public void PHD2_s_error_waits_for_a_mount_where_the_scale_needs_one(PulseUnit unit)
    {
        var data = new ChartsViewModel(_time);
        data.StartStop(ChartKind.Pulses, State(), PhdState.Off);
        var phd = new PhdState(PhdLink.Connected, null, [new PhdStep(1, _time.Now.UtcDateTime, 1.5, -0.5)]);

        data.Sample(State(), phd, new ChartSettings());

        var line = Line(data.PulseView(new PulseChartSettings { Scale = unit }), "ChartRaPhd");
        line.Points.ShouldBeEmpty();
        line.Latest.ShouldBeNull();
    }

    [Fact]
    public void The_plot_measures_in_degrees_steps_and_from_zero()
    {
        _h.Slots[1].Connect(MountPanel.Client);
        var state = Panel().Read();
        var data = new ChartsViewModel();
        var chosen = new ChartSettings();
        data.StartStop(ChartKind.Plot, state, PhdState.Off);
        data.Sample(state, PhdState.Off, chosen);
        var degrees = state.Snapshot!.Axis2.Degrees;
        double At(PlotSettings plot) => Line(data.PlotView(plot), "Axis2").Points[0].Value;

        At(chosen.Plot with { Scale = PlotScale.Degrees }).ShouldBe(degrees, 1e-9);
        At(chosen.Plot with { Scale = PlotScale.Degrees, ZeroBased = true }).ShouldBe(degrees - 90, 1e-9);
        At(chosen.Plot).ShouldBe(degrees * 3600, 1e-6);
        At(chosen.Plot with { Scale = PlotScale.Steps })
            .ShouldBe(Math.Round(degrees / 360 * state.Scales!.StepsPerRevolutionAxis2));
    }

    [Fact]
    public void Points_are_logged_only_when_logging_is_on()
    {
        var data = new ChartsViewModel(_time);
        data.StartStop(ChartKind.Pulses, State(), PhdState.Off);
        var quiet = new ChartSettings();
        var logged = quiet with { Pulses = quiet.Pulses with { Logging = true } };

        data.Sample(State(Pulse(Axis.Axis1, 100)), PhdState.Off, quiet).ShouldBeEmpty();
        var points = data.Sample(State(Pulse(Axis.Axis1, 100)), PhdState.Off, logged);

        // GSServer's chart log: a Start, the settings, the six series, then the point.
        points.ShouldAllBe(p => p.Chart == "Pulses" && p.Point.StartsWith("1|"));
        points[0].Point.ShouldEndWith("|Start|Pulses");
        points.Select(p => p.Point.Split('|')[1]).Distinct().ShouldBe(["1", "3", "5", "4"]);
        points.Count(p => p.Point.Split('|')[1] == "5").ShouldBe(6);
        points[^1].Point.Split('|')[^1].ShouldBe("Values1");

        // The next point needs no heading.
        data.Sample(State(Pulse(Axis.Axis1, 100), Pulse(Axis.Axis2, 100)), PhdState.Off, logged)
            .Select(p => p.Point.Split('|')[^1]).ShouldContain("Values2");

        Panel().LogChart("Pulses", [points[0].Point]);
        _h.Monitor.ChartLines.ShouldHaveSingleItem().ShouldBe((1, "Pulses", points[0].Point));
    }

    // ---- The drawing ------------------------------------------------------------------------------------

    private static (ChartLine, ChartView) Drawn(SeriesStyle style, int size, params double[] values)
    {
        var from = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var line = new ChartLine("Axis1", new ChartSeries(true, "#000000", style, size),
            [.. values.Select((v, i) => new ChartPoint(from.AddSeconds(i * 5), v))], null);
        return (line, new ChartView([line], from, from.AddSeconds(10), -10, 10));
    }

    [Theory]
    [InlineData(SeriesStyle.Line, "M0 200L500 0L1000 400")]
    [InlineData(SeriesStyle.Step, "M0 200H500V0H1000V400")]
    [InlineData(SeriesStyle.Column, "M0 200V200M500 200V0M1000 200V400")]
    [InlineData(SeriesStyle.Scatter, "")]
    public void Each_style_draws_its_own_path(SeriesStyle style, string expected)
    {
        var (line, view) = Drawn(style, 0, 0, 10, -10);

        ChartDrawing.Strokes(line, view).ShouldBe(expected);
    }

    [Fact]
    public void A_scatter_draws_points_even_with_no_size_chosen()
    {
        var (line, view) = Drawn(SeriesStyle.Scatter, 0, 10);

        ChartDrawing.Points(line, view).ShouldBe("M0 0h0");
        ChartDrawing.PointWidth(line.Choice).ShouldBeGreaterThan(0);
    }

    [Fact]
    public void Thinning_a_long_line_keeps_its_spikes()
    {
        var from = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var points = Enumerable.Range(0, 5000)
            .Select(i => new ChartPoint(from.AddMilliseconds(i * 2), i == 2501 ? 10 : 0)).ToList();
        var line = new ChartLine("Axis1", new ChartSeries(true, "#000000", SeriesStyle.Line), points, null);
        var view = new ChartView([line], from, from.AddSeconds(10), -10, 10);

        var path = ChartDrawing.Strokes(line, view);

        path.Count(c => c is 'L' or 'M').ShouldBeLessThan(1300);
        path.ShouldContain(" 0L");
    }

    [Fact]
    public void Chart_choices_that_cannot_be_drawn_are_refused() =>
        Should.Throw<SettingsException>(() => _h.Settings.UpdateSlot(1, s => s with
        {
            Charts = new ChartSettings
            {
                Plot = new PlotSettings { Axis1 = new ChartSeries(true, "red", SeriesStyle.Line) }
            }
        }));
}
