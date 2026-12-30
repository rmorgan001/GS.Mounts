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
using System.Globalization;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.WebUI.Tours;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the drift alignment card draws and allows, from the state the server gives it.</summary>
public sealed class DriftCardTests
{
    private static readonly DriftSettings Settings = new();

    private static DriftState Measured(params (double Seconds, double Arcseconds)[] points)
    {
        var samples = points.Select(p => new DriftSample(p.Seconds, p.Arcseconds)).ToList();
        return new DriftState
        {
            Stage = DriftStage.Azimuth, Phase = DriftPhase.Measuring, Samples = samples, MeasureSeconds = 180,
            Fit = DriftFit.Of(samples)
        };
    }

    [Theory]
    [InlineData(DriftPhase.Idle, true, false, false)]
    [InlineData(DriftPhase.Done, true, false, false)]
    [InlineData(DriftPhase.Failed, true, false, false)]
    [InlineData(DriftPhase.Preparing, false, false, true)]
    [InlineData(DriftPhase.AwaitingConfirm, false, false, true)]
    [InlineData(DriftPhase.Slewing, false, false, true)]
    [InlineData(DriftPhase.Measuring, false, false, true)]
    [InlineData(DriftPhase.Adjusting, false, true, true)]
    [InlineData(DriftPhase.Paused, false, false, true)]
    public void The_buttons_follow_the_phase(DriftPhase phase, bool start, bool again, bool stop)
    {
        var state = new DriftState { Phase = phase };

        (DriftCardView.CanStart(state), DriftCardView.CanMeasureAgain(state), DriftCardView.CanStop(state))
            .ShouldBe((start, again, stop));
    }

    // From the review of 2026-12-25: a press then would do nothing.
    [Theory]
    [InlineData(DriftPhase.Done)]
    [InlineData(DriftPhase.Failed)]
    public void No_stage_is_offered_while_the_last_one_is_still_putting_PHD2_back(DriftPhase phase)
    {
        var state = new DriftState { Phase = phase, Ending = true };

        (DriftCardView.CanStart(state), DriftCardView.CanStop(state)).ShouldBe((false, false));
        DriftCardView.CanStart(state with { Ending = false }).ShouldBeTrue();
    }

    [Fact]
    public void The_question_is_shown_only_while_a_slew_waits_with_its_target()
    {
        var target = new DriftTargetState(DriftTargets.Azimuth(51.5, 6, 10), null, null);

        DriftCardView.Confirming(new DriftState { Phase = DriftPhase.AwaitingConfirm, Target = target }).ShouldBeTrue();
        DriftCardView.Confirming(new DriftState { Phase = DriftPhase.AwaitingConfirm }).ShouldBeFalse();
        DriftCardView.Confirming(new DriftState { Phase = DriftPhase.Slewing, Target = target }).ShouldBeFalse();
    }

    [Fact]
    public void The_readout_is_green_only_under_the_target_accuracy()
    {
        DriftCardView.UnderTarget(new DriftState { ErrorArcminutes = 1.9 }, Settings).ShouldBeTrue();
        DriftCardView.UnderTarget(new DriftState { ErrorArcminutes = 2.0 }, Settings).ShouldBeFalse();
        DriftCardView.UnderTarget(new DriftState(), Settings).ShouldBeFalse();
        DriftCardView.UnderTarget(new DriftState { ErrorArcminutes = 3 }, Settings with { TargetAccuracyArcminutes = 4 }).ShouldBeTrue();
    }

    // What the card says to stop at and what the service then calls finished are both read from this.
    [Theory]
    [InlineData(NudgeAdvice.AsNearAsMeasured, 6.0, null, DriftNote.None, true)]
    [InlineData(NudgeAdvice.AsNearAsMeasured, 6.0, 3.0, DriftNote.Noisy, true)]
    [InlineData(NudgeAdvice.AsNearAsMeasured, 6.0, 3.0, DriftNote.StarShowsTooLittle, false)]
    [InlineData(NudgeAdvice.TurnOtherWay, 3.0, 3.0, DriftNote.None, true)]
    [InlineData(null, 2.9, 3.0, DriftNote.None, true)]
    [InlineData(null, 2.9, 3.0, DriftNote.StarShowsTooLittle, false)]
    [InlineData(null, 3.1, 3.0, DriftNote.None, false)]
    [InlineData(NudgeAdvice.Unclear, 6.0, null, DriftNote.Noisy, false)]
    [InlineData(null, null, 3.0, DriftNote.None, false)]
    public void A_figure_is_as_near_as_can_be_measured_by_its_advice_or_by_refraction(
        NudgeAdvice? advice, double? error, double? refraction, DriftNote note, bool near) =>
        new DriftState { Advice = advice, ErrorArcminutes = error, RefractionArcminutes = refraction, Note = note }
            .AsNearAsCanBeMeasured.ShouldBe(near);

    [Theory]
    [InlineData(DriftStatus.NotStarted, false)]
    [InlineData(DriftStatus.Measuring, false)]
    [InlineData(DriftStatus.Adjusting, false)]
    [InlineData(DriftStatus.Done, true)]
    [InlineData(DriftStatus.AsNear, true)]
    public void A_stage_is_finished_when_it_is_done_or_as_near_as_can_be_measured(DriftStatus status, bool finished) =>
        new DriftStageState(status, 3).Finished.ShouldBe(finished);

    [Fact]
    public void Nothing_to_say_has_no_words() => DriftCardView.NoteKey(DriftNote.None, null).ShouldBeNull();

    [Fact]
    public void Numbers_are_written_in_the_persons_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            DriftCardView.Arcminutes(6.44).ShouldBe("6,4");
            DriftCardView.Error(new DriftStageState(DriftStatus.Adjusting, 3.26)).ShouldBe("3,3");
            DriftCardView.Error(DriftStageState.None).ShouldBeNull();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
        DriftCardView.Hms(6.5).ShouldBe("06:30:00");
        DriftCardView.Hms(-0.5).ShouldBe("23:30:00");
    }

    [Fact]
    public void The_plot_with_no_samples_is_empty_but_has_room_for_the_whole_measurement()
    {
        var plot = DriftPlotView.Of(new DriftState { MeasureSeconds = 180 }, Settings);

        plot.Points.ShouldBeEmpty();
        plot.Line.ShouldBeNull();
        (plot.FromSeconds, plot.ToSeconds).ShouldBe((0, 180));
        plot.LowArcseconds.ShouldBeLessThan(0);
        plot.HighArcseconds.ShouldBeGreaterThan(0);
    }

    [Fact]
    public void The_plot_holds_the_samples_the_fitted_line_and_zero()
    {
        var plot = DriftPlotView.Of(Measured((0, 2), (30, 4), (60, 6), (90, 8)), Settings);

        plot.Points.ShouldBe([(0, 2), (30, 4), (60, 6), (90, 8)]);
        plot.Line.ShouldNotBeNull();
        plot.Line!.Value.From.Y.ShouldBe(2, 1e-9);
        plot.Line.Value.To.Y.ShouldBe(8, 1e-9);
        (plot.FromSeconds, plot.ToSeconds).ShouldBe((0, 180));
        plot.LowArcseconds.ShouldBeLessThanOrEqualTo(0);
        plot.HighArcseconds.ShouldBeGreaterThan(8);
    }

    [Fact]
    public void A_window_shows_only_the_latest_minutes()
    {
        var samples = Enumerable.Range(0, 13).Select(i => ((double)i * 10, (double)i)).ToArray();

        var plot = DriftPlotView.Of(Measured(samples), Settings with { PlotWindowMinutes = 1 });

        (plot.FromSeconds, plot.ToSeconds).ShouldBe((60, 120));
        plot.Points.First().X.ShouldBe(60);
        plot.Points.Last().X.ShouldBe(120);
    }

    [Fact]
    public void A_measurement_longer_than_expected_stretches_the_plot_rather_than_leaving_it()
    {
        var plot = DriftPlotView.Of(Measured((0, 0), (100, 1), (200, 2)), Settings);

        plot.ToSeconds.ShouldBe(200);
    }

    [Fact]
    public void Points_are_placed_across_the_drawing_with_the_high_values_at_the_top()
    {
        var plot = new DriftPlotView([], null, 0, 100, -10, 10);

        plot.At(0, 10, 300, 120).ShouldBe((0, 0));
        plot.At(100, -10, 300, 120).ShouldBe((300, 120));
        plot.At(50, 0, 300, 120).ShouldBe((150, 60));
    }

    [Fact]
    public void Every_word_the_card_can_say_is_in_each_language()
    {
        var keys = new List<string>
        {
            "DriftReadoutNone", "DriftReadoutNoFigure", "DriftReadoutLast", "DriftConfirmQuestion", "DriftConfirmSide",
            "DriftFit", "DriftProgress", DriftCardView.MeasureAgainHintKey(DriftState.None, Settings)
        };
        keys.AddRange(new[]
            {
                "BothDone", "AltitudeNext", "FindingAgain", "MeasureFreshAzimuth", "MeasureFreshAltitude", "Try",
                "DoneShowsLittle", "OnceMore", "Next", "Detail", "DoneCheck", "PuttingBack"
            }
            .Select(n => "DriftBar" + n));
        foreach (var stage in Enum.GetValues<DriftStage>())
        {
            var states = Enum.GetValues<DriftPhase>().Select(p => new DriftState { Phase = p, Stage = stage }).ToList();
            keys.AddRange(states.Select(DriftCardView.PhaseKey));
            keys.AddRange(states.Select(s => DriftCardView.PhaseKey(s with { Advice = NudgeAdvice.Unclear })));
            keys.AddRange(states.Select(s => DriftCardView.MeasureAgainHintKey(s, Settings)));
            var near = new DriftState
            {
                Phase = DriftPhase.Adjusting, Stage = stage, ErrorArcminutes = 3, Advice = NudgeAdvice.AsNearAsMeasured
            };
            keys.AddRange([DriftCardView.PhaseKey(near), DriftCardView.MeasureAgainHintKey(near, Settings)]);
            keys.Add(DriftCardView.MeasureAgainHintKey(near with { Note = DriftNote.StarShowsTooLittle }, Settings));
            keys.AddRange(Enum.GetValues<DriftNote>().Select(n => DriftCardView.NoteKey(n, stage)).OfType<string>());
            keys.AddRange(Enum.GetValues<NudgeAdvice>().Select(a => DriftCardView.AdviceKey(a, stage)));
        }
        keys.AddRange(Enum.GetValues<DriftStatus>().Select(DriftCardView.StatusKey));
        keys.AddRange(Enum.GetValues<DriftPhdLink>().Select(DriftCardView.LinkKey));
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        foreach (var language in new[] { "", ".de-DE", ".fr-FR", ".it-IT", ".zh-CN" })
        {
            var words = File.ReadAllText(Path.Combine(folder, "src", "GS.Mounts.Localization", $"Strings{language}.resx"));
            foreach (var key in keys) words.ShouldContain($"name=\"{key}\"", Case.Sensitive, $"{language} {key}");
        }
    }

    [Fact]
    public void The_polar_topic_also_lights_what_the_drift_card_draws()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        var pages = Path.Combine(folder, "src", "GS.Mounts.WebUI", "Pages");
        var tab = File.ReadAllText(Path.Combine(pages, "PolarTab.razor"));
        var front = File.ReadAllText(Path.Combine(pages, "DriftFront.razor"));
        tab.ShouldContain("drift-card");
        foreach (var word in new[]
                 {
                     "drift-header", "drift-stages", "drift-bar", "drift-readout", "drift-plot-wrap", "drift-buttons"
                 })
            front.ShouldContain(word);
        var selectors = TourSteps.Topics.Single(t => t.Name == "PolarTab").Steps.Where(s => s.Selector.Contains("drift-card")).ToList();
        selectors.Count.ShouldBe(7);
        selectors.ShouldContain(s => s.Selector == ".drift-card .drift-bar" && s.Key == "DriftBar");
    }
}

/// <summary>The Polar tab as the server draws it.</summary>
public sealed class PolarTabPageTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task The_polar_tab_draws_both_cards_with_the_drift_card_ready_to_start()
    {
        _h.Configure(1);
        var session = _h.Session();
        session.Connect(1);
        var port = TestPort.Next();
        await using var host = await GS.Mounts.LocalServer.Web.WebUiHost.StartAsync(
            port, new GS.Mounts.LocalServer.Web.SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites), _h.Monitor,
            new GS.Mounts.LocalServer.Web.CircuitTracker(_h.Clock),
            setup: new GS.Mounts.LocalServer.Web.SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1?tab=polar"));

        // A string parameter given as plain text, not @expression, shows the code itself.
        page.ShouldNotContain("_view.");
        page.ShouldContain("pole-clock-card");
        page.ShouldContain("drift-card");
        page.ShouldContain("drift-stages");
        page.ShouldContain("Start azimuth");
        page.ShouldContain("Start altitude");
        System.Text.RegularExpressions.Regex.IsMatch(page, "<button[^>]*disabled[^>]*>\\s*Measure again").ShouldBeTrue();
    }

    [Fact]
    public async Task An_altitude_azimuth_mount_gets_the_note_and_neither_card()
    {
        _h.Configure(1, s => s with { DriverSettings = new System.Text.Json.Nodes.JsonObject { ["mountType"] = "AltAz" } });
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await GS.Mounts.LocalServer.Web.WebUiHost.StartAsync(
            port, new GS.Mounts.LocalServer.Web.SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor, sites: _h.Sites), _h.Monitor,
            new GS.Mounts.LocalServer.Web.CircuitTracker(_h.Clock),
            setup: new GS.Mounts.LocalServer.Web.SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1?tab=polar"));

        page.ShouldContain("Polar alignment applies to equatorial mounts only");
        page.ShouldNotContain("drift-card");
        page.ShouldNotContain("pole-clock-card");
    }
}
