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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The drift card's help, its Getting started window and what it warns of, and the pole clock's words.</summary>
public sealed class DriftCardPageTests
{
    private static Task<string> Front(DriftState state) =>
        Drawn<DriftFront>(new() { ["State"] = state, ["Settings"] = new DriftSettings(), ["Slot"] = 1 });

    private static void HasHelp(string page, string button)
    {
        var found = Regex.IsMatch(page, $"<(button|a)\\b[^>]*>\\s*{Regex.Escape(button)}\\s*</(button|a)>\\s*<details class=\"help-tip\">");
        found.ShouldBeTrue($"{button}: {page}");
    }

    [Fact]
    public async Task Each_button_on_the_front_has_its_own_help()
    {
        var page = await Front(DriftState.None);

        foreach (var button in new[] { "Start azimuth", "Start altitude", "Measure again", "Stop", "Getting started" }) HasHelp(page, button);
        // The stages, the figure and the plot each say what they are.
        Regex.Matches(page, "<details class=\"help-tip\">").Count.ShouldBeGreaterThanOrEqualTo(8);
        page.ShouldContain("href=\"mount/1/drift-start\"");
    }

    [Fact]
    public async Task The_question_before_a_slew_has_help_on_both_answers()
    {
        var page = await Front(new DriftState
        {
            Stage = DriftStage.Azimuth, Phase = DriftPhase.AwaitingConfirm,
            Target = new DriftTargetState(DriftTargets.Azimuth(51.5, 6, 10), null, null)
        });

        HasHelp(page, "Slew");
        HasHelp(page, "Cancel");
    }

    [Fact]
    public async Task The_getting_started_window_says_what_drift_alignment_is_why_and_how_to_tell_it_works()
    {
        var page = await Drawn<DriftStart>(new() { ["Slot"] = 1 });

        string[] said =
        [
            "What is drift alignment?", "How it works", "Why you need it", "Words used", "Steps", "Press Start azimuth",
            "Run azimuth once more", "How to know it is working", "It is not working if"
        ];
        var at = said.Select(s => page.IndexOf(s, StringComparison.Ordinal)).ToArray();
        at.ShouldAllBe(i => i >= 0, page);
        at.ShouldBe(at.Order());
        // As the Points window has it: the part on telling whether it works stands out in yellow.
        page.ShouldContain("class=\"pm-working-start\"");
    }

    [Fact]
    public async Task The_azimuth_figure_is_said_as_a_turn_at_the_base()
    {
        var page = await Front(new DriftState
        {
            Stage = DriftStage.Azimuth, Phase = DriftPhase.Adjusting, ErrorArcminutes = 6, BaseTurnArcminutes = 9.6
        });

        page.ShouldContain("At the mount’s base that is 9.6′ of azimuth.");
    }

    [Fact]
    public async Task The_altitude_figure_is_given_with_its_refraction_and_a_warning_while_azimuth_is_not_done()
    {
        var state = new DriftState
        {
            Stage = DriftStage.Altitude, Phase = DriftPhase.Adjusting, ErrorArcminutes = 3, RefractionArcminutes = 3.9,
            Advice = NudgeAdvice.TurnOtherWay
        };

        var page = await Front(state);

        page.ShouldContain("Refraction alone can read as about 3.9′ here");
        page.ShouldContain("Azimuth is not Done");
        // Already as near as it can be told: no way to turn is given.
        page.ShouldNotContain("the other way");
        (await Front(state with { Azimuth = new DriftStageState(DriftStatus.Done, 1) })).ShouldNotContain("Azimuth is not Done");
        (await Front(state with { Azimuth = new DriftStageState(DriftStatus.AsNear, 3) }))
            .ShouldNotContain("Azimuth is not Done");
        (await Front(state with { ErrorArcminutes = 9 })).ShouldContain("turn the altitude knob the other way");
    }

    // From the review of 2026-12-24.
    [Theory]
    [InlineData(DriftPhase.Measuring)]
    [InlineData(DriftPhase.Settling)]
    [InlineData(DriftPhase.Failed)]
    [InlineData(DriftPhase.Idle)]
    public async Task An_error_that_no_longer_stands_is_said_as_the_last_measured_and_never_with_a_way_to_turn(DriftPhase phase)
    {
        // The way to turn and the turn at the base are in the state, as they are left there: the card does not say
        // them of an error that no longer stands.
        var page = await Front(new DriftState
        {
            Stage = DriftStage.Azimuth, Phase = phase, LastErrorArcminutes = 1.5,
            Advice = NudgeAdvice.KeepTurning, BaseTurnArcminutes = 2.4,
            Azimuth = new DriftStageState(DriftStatus.Adjusting, 1.5)
        });

        page.ShouldContain("Azimuth: last measured 1.5′");
        page.ShouldNotContain("Azimuth: error");
        page.ShouldNotContain("keep turning");
        page.ShouldNotContain("drift-readout ok", Case.Sensitive, "under the target, but not the present error: not green");
        page.ShouldNotContain("<p class=\"drift-readout\">Start a stage");
        page.ShouldNotContain("At the mount’s base");
    }

    [Fact]
    public void The_readout_is_green_only_when_refraction_could_not_put_it_over_the_target() =>
        DriftCardView.UnderTarget(new DriftState { ErrorArcminutes = 0.5, RefractionArcminutes = 3 }, new DriftSettings())
            .ShouldBeFalse();

    [Fact]
    public async Task A_guide_mode_still_owed_is_said_with_a_button_to_put_it_back()
    {
        var page = await Front(new DriftState { DecModeOwed = "Auto" });

        page.ShouldContain("PHD2’s Dec guiding is still Off. Set it back to Auto.");
        HasHelp(page, "Set it back");
        (await Front(DriftState.None)).ShouldNotContain("still Off");
    }

    private static PoleClockState Clock(PoleClockSettings settings, bool running = false) => new(
        true, new PoleClockReading(PoleStar.Polaris, 3, 89.36, 10, 7, 0.64, 255, 75, 0.01), "Home", 51.5, -1,
        new DateTime(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc), 20, true, true, false, settings, running);

    [Fact]
    public async Task The_direct_sky_view_says_it_is_not_what_the_polar_scope_shows()
    {
        var direct = new PoleClockSettings { Convention = ReticleConvention.DirectSkyView };

        (await Drawn<PoleClockFront>(new() { ["State"] = Clock(direct) })).ShouldContain("as seen by eye, not through the polar scope");
        (await Drawn<PoleClockFront>(new() { ["State"] = Clock(new PoleClockSettings()) })).ShouldNotContain("as seen by eye");
        var back = await Drawn<PoleClockBack>(new() { ["Draft"] = direct });
        Regex.IsMatch(back, "<select name=\"poleOrientation\"[^>]*disabled").ShouldBeTrue(back);
    }

    [Fact]
    public async Task The_refraction_note_says_to_add_nothing()
    {
        var page = await Drawn<PoleClockFront>(new() { ["State"] = Clock(new PoleClockSettings { Refraction = true }) });

        page.ShouldContain("Placing the star on the dot already aims at the refracted pole, 0.6′ above the true pole. Add nothing more.");
    }

    [Fact]
    public async Task While_a_drift_alignment_runs_the_clock_gives_no_advice_that_would_end_it()
    {
        var page = await Drawn<PoleClockFront>(new() { ["State"] = Clock(new PoleClockSettings(), running: true) });

        page.ShouldContain("A drift alignment is running");
        page.ShouldNotContain("pole-ra-home");
        page.ShouldNotContain("Turn RA to home first");
        (await Drawn<PoleClockFront>(new() { ["State"] = Clock(new PoleClockSettings()) })).ShouldContain("pole-ra-home");
    }

    // The clock beside a running stage must not be able to turn the mount.
    [Fact]
    public async Task The_server_refuses_to_turn_RA_home_while_a_drift_alignment_runs()
    {
        // A PHD2 that never answers, so that the stage stays running. It is the test's own: an address on the network
        // that was expected not to answer was reached for before, and a network that refuses it at once ends the stage.
        using var h = new SessionHarness(withAlerts: false)
        {
            Phd = (_, token) =>
            {
                var never = new TaskCompletionSource<GS.Mounts.Infrastructure.Phd.IPhdGuide>();
                token.Register(() => never.TrySetCanceled(token));
                return never.Task;
            }
        };
        h.Configure(1, s => s with { DriverSettings = new JsonObject { ["mountType"] = "GermanPolar" } });
        var session = h.Slots[1];
        session.Connect(1);
        var panel = new MountPanel(session, h.Settings, new PulseHistory());
        session.Command(layer => layer.Tracking = true);
        await session.Command(layer => layer.SlewToCoordinatesAsync(
            new EquatorialCoordinates((layer.SiderealTimeHours + 21) % 24, 40)));
        session.Drift.Start(DriftStage.Azimuth).ShouldBeTrue();
        session.DriftRunning.ShouldBeTrue();

        Should.Throw<InvalidOperationException>(panel.RotateRaToHome).Message.ShouldContain("drift alignment");

        session.Mount.Layer.Slewing.ShouldBeFalse();
        session.Drift.Stop();
    }

    [Theory]
    [InlineData("")]
    [InlineData(".de-DE")]
    [InlineData(".fr-FR")]
    [InlineData(".it-IT")]
    [InlineData(".zh-CN")]
    public void Every_new_word_is_in_each_language(string language)
    {
        var words = File.ReadAllText(Source("GS.Mounts.Localization", $"Strings{language}.resx"));
        var keys = new List<string>
        {
            "DriftBaseTurn", "DriftRefraction", "DriftAzimuthFirst", "DriftDecOwed", "DriftDecRestore", "HintDriftDecRestore",
            "TipDriftStart", "DriftWhatTitle", "DriftWhat", "DriftHowTitle", "DriftHow", "DriftWhyTitle", "DriftWhy",
            "DriftTermsTitle", "DriftStepsTitle", "DriftWorkingTitle", "DriftWorkingIntro", "DriftWorkingNot",
            "PoleClockByEye", "PoleClockInUseDirect", "PoleClockInUseCustom", "PoleClockDriftRunning"
        };
        keys.AddRange(Enumerable.Range(1, 4).Select(i => "DriftTerm" + i));
        keys.AddRange(Enumerable.Range(1, 8).Select(i => "DriftStep" + i));
        keys.AddRange(Enumerable.Range(1, 6).Select(i => "DriftWorking" + i));
        keys.AddRange(new[] { "StartAzimuth", "StartAltitude", "MeasureAgain", "Stop", "Confirm", "Cancel", "Restore", "Stages", "Readout", "Plot" }
            .Select(n => "DriftHelp" + n));
        foreach (var key in keys) words.ShouldContain($"name=\"{key}\"", Case.Sensitive, key);
    }

    private static string Source(string project, string file)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln"))) folder = folder.Parent;
        return Path.Combine(folder!.FullName, "src", project, file);
    }

    private static async Task<string> Drawn<T>(Dictionary<string, object?> with) where T : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<IJSRuntime>(new NoScript());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(with))).ToHtmlString()));
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }
}
