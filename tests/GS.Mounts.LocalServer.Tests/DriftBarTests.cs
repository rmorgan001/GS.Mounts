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
using System.Collections;
using System.Globalization;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The drift card's message bar, what it says for each state, and the button marked as the next.</summary>
public sealed class DriftBarTests
{
    private static readonly DriftSettings Settings = new();

    private static readonly DriftStageState Finished = new(DriftStatus.Done, 1);

    private static readonly DriftStageState Near = new(DriftStatus.AsNear, 3);

    private static readonly DriftTargetState Target = new(DriftTargets.Azimuth(51.5, 6, 10), null, null);

    // Every note the service ends a stage with.
    private static readonly DriftNote[] Endings =
    [
        DriftNote.PhdNotRunning, DriftNote.PhdNotConnected, DriftNote.PhdNotCalibrated, DriftNote.PhdFailed,
        DriftNote.PhdGuidingStopped, DriftNote.PhdNotSettled, DriftNote.PhdNoPicture, DriftNote.PhdNoStar,
        DriftNote.NoMount, DriftNote.AltAzMount, DriftNote.TrackingOff, DriftNote.TargetRefused, DriftNote.NoTarget,
        DriftNote.SlewFailed, DriftNote.Unexpected, DriftNote.TooFewSamples, DriftNote.TooNearMeridian,
        DriftNote.NoRoomBeforeLimit, DriftNote.MountChanged
    ];

    private static readonly DriftNote[] Pauses =
    [
        DriftNote.StarLost, DriftNote.GuidingStopped, DriftNote.ConnectionLost, DriftNote.NoCalibration,
        DriftNote.NoFrames
    ];

    private static readonly DriftNote[] Others =
    [
        DriftNote.None, DriftNote.LargeError, DriftNote.Noisy, DriftNote.TargetMoved, DriftNote.StarShowsTooLittle,
        DriftNote.Busy // never said by the service
    ];

    private static DriftState At(DriftPhase phase, DriftStage stage = DriftStage.Azimuth) =>
        new() { Phase = phase, Stage = stage, Target = Target };

    private static DriftState Ended(DriftNote note, DriftStage stage) =>
        At(DriftPhase.Failed, stage) with { Note = note, Detail = "what it said", SettleTries = 3 };

    // ---- What the bar is about ----

    [Theory]
    [InlineData(DriftPhase.Preparing, DriftBarKind.Working)]
    [InlineData(DriftPhase.Slewing, DriftBarKind.Working)]
    [InlineData(DriftPhase.Acquiring, DriftBarKind.Working)]
    [InlineData(DriftPhase.Settling, DriftBarKind.Working)]
    [InlineData(DriftPhase.Measuring, DriftBarKind.Working)]
    [InlineData(DriftPhase.Reporting, DriftBarKind.Working)]
    [InlineData(DriftPhase.AwaitingConfirm, DriftBarKind.YourTurn)]
    [InlineData(DriftPhase.Adjusting, DriftBarKind.YourTurn)]
    [InlineData(DriftPhase.Paused, DriftBarKind.Paused)]
    [InlineData(DriftPhase.Failed, DriftBarKind.Ended)]
    [InlineData(DriftPhase.Done, DriftBarKind.Done)]
    public void Each_phase_has_its_kind_of_bar(DriftPhase phase, DriftBarKind kind) =>
        DriftCardView.BarKind(At(phase)).ShouldBe(kind);

    [Theory]
    [InlineData(false, false, DriftBarKind.YourTurn, DriftButton.StartAzimuth, "Press Start azimuth to begin")]
    [InlineData(false, true, DriftBarKind.YourTurn, DriftButton.StartAzimuth, "Press Start azimuth to begin")]
    [InlineData(true, false, DriftBarKind.YourTurn, DriftButton.StartAltitude,
        "Press Start altitude next: azimuth is done")]
    [InlineData(true, true, DriftBarKind.Done, DriftButton.StartAzimuth, "Azimuth and altitude are done")]
    public async Task With_nothing_running_the_bar_says_what_to_press_next(
        bool azimuth, bool altitude, DriftBarKind kind, DriftButton next, string title)
    {
        var state = new DriftState
        {
            Azimuth = azimuth ? Finished : DriftStageState.None, Altitude = altitude ? Finished : DriftStageState.None
        };

        (DriftCardView.BarKind(state), DriftCardView.NextButton(state)).ShouldBe((kind, next));
        var bar = await Bar(state);
        bar.Title.ShouldBe(title);
        bar.Note.ShouldBe(azimuth && altitude
            ? "Turning the altitude knob can move azimuth a little. Press Start azimuth once more to check it."
            : "");
    }

    // What the last report said to do is of the reading before: turning a knob now would spoil the star being settled
    // on.
    [Theory]
    [InlineData(DriftPhase.Preparing)]
    [InlineData(DriftPhase.Slewing)]
    [InlineData(DriftPhase.Acquiring)]
    [InlineData(DriftPhase.Settling)]
    public async Task A_working_bar_does_not_go_on_with_what_the_last_report_said(DriftPhase phase)
    {
        foreach (var note in new[] { DriftNote.LargeError, DriftNote.Noisy, DriftNote.StarShowsTooLittle })
        {
            var bar = await Bar(At(phase) with { Note = note, SettleTry = 1, SettleTries = 3 });

            (bar.Kind, bar.Note).ShouldBe(("working", ""), note.ToString());
        }
    }

    // ---- While PHD2 is put back ----

    private const string PuttingBack = "Wait: PHD2 is being put back as it was";

    [Theory]
    [InlineData(DriftPhase.Adjusting)]
    [InlineData(DriftPhase.AwaitingConfirm)]
    [InlineData(DriftPhase.Acquiring)]
    [InlineData(DriftPhase.Paused)]
    [InlineData(DriftPhase.Idle)]
    public async Task A_stage_that_was_stopped_says_that_PHD2_is_being_put_back(DriftPhase phase)
    {
        var state = At(phase) with
        {
            Ending = true, Note = DriftNote.LargeError, SettleTry = 2, SettleTries = 3, Azimuth = Finished,
            Altitude = Finished
        };

        var bar = await Bar(state);
        (bar.Kind, bar.Title, bar.Note, bar.Wait).ShouldBe(("working", PuttingBack, "", ""));
        var page = await Front(state);
        Marked(page).ShouldBeEmpty();
        page.ShouldNotContain("drift-confirm", Case.Sensitive, "a question whose answer does nothing");
        DriftCardView.CanMeasureAgain(state).ShouldBeFalse();
    }

    [Theory]
    [InlineData(DriftPhase.Failed, "ended", "Azimuth: the stage has stopped",
        "Guiding was stopped in PHD2. Press Start azimuth to try again.")]
    [InlineData(DriftPhase.Done, "done", "Azimuth is done", "Press Start altitude next.")]
    public async Task A_stage_that_ended_by_itself_keeps_its_message_and_adds_that_PHD2_is_being_put_back(
        DriftPhase phase, string kind, string title, string note)
    {
        var state = At(phase) with
        {
            Note = phase == DriftPhase.Failed ? DriftNote.PhdGuidingStopped : DriftNote.None, Azimuth = Finished
        };

        var ending = await Bar(state with { Ending = true });
        (ending.Kind, ending.Title, ending.Note, ending.Wait).ShouldBe((kind, title, note, PuttingBack));
        ending.Html.TrimEnd().ShouldMatch(PuttingBack + "</p>\\s*</div>\\s*</div>$", "it is the last line");
        (await Bar(state)).Wait.ShouldBe("");
    }

    // The figure is of a stage that is over, and the bar says to wait: nothing beside it may say to turn or to press.
    [Theory]
    [InlineData(DriftStage.Azimuth, "Azimuth: last measured 6.0′")]
    [InlineData(DriftStage.Altitude, "Altitude: last measured 6.0′")]
    public async Task While_a_stopped_stage_is_put_back_its_figure_is_the_last_one_with_no_way_to_turn(
        DriftStage stage, string words)
    {
        var state = At(DriftPhase.Adjusting, stage) with
        {
            ErrorArcminutes = 6, Advice = NudgeAdvice.KeepTurning, BaseTurnArcminutes = 9, RefractionArcminutes = 1
        };
        var stopping = await Front(state with { Ending = true });

        stopping.ShouldContain(words);
        stopping.ShouldNotContain("error 6.0′");
        stopping.ShouldNotContain("keep turning");
        stopping.ShouldNotContain("At the mount’s base");
        stopping.ShouldNotContain("Refraction alone");

        var running = await Front(state);
        running.ShouldContain("error 6.0′");
        running.ShouldContain("keep turning");
        running.ShouldContain("At the mount’s base");
        running.ShouldContain("Refraction alone");
    }

    // Its figure is the present error, also in the moment before PHD2 has been put back.
    [Fact]
    public async Task A_stage_that_is_done_keeps_its_figure_while_PHD2_is_put_back()
    {
        var page = await Front(At(DriftPhase.Done) with { ErrorArcminutes = 1, Ending = true });

        page.ShouldContain("Azimuth: error 1.0′");
        page.ShouldContain("drift-readout ok");
    }

    [Fact]
    public async Task A_figure_to_be_checked_is_not_green_though_it_is_under_the_target()
    {
        var done = At(DriftPhase.Done) with { ErrorArcminutes = 1 };

        (await Front(done)).ShouldContain("drift-readout ok");
        var check = await Front(done with { Note = DriftNote.StarShowsTooLittle });
        check.ShouldContain("Azimuth: done, but check it");
        check.ShouldContain("Azimuth: error 1.0′");
        check.ShouldNotContain("drift-readout ok");
    }

    // ---- The place of the figure ----

    [Fact]
    public async Task Only_a_card_on_which_nothing_has_run_says_to_start_a_stage_for_the_figure()
    {
        const string start = "Start a stage to measure its error.", none = "No figure yet.";
        (await Front(new DriftState())).ShouldContain(start);
        (await Front(new DriftState())).ShouldNotContain(none);

        foreach (var phase in new[]
                 {
                     DriftPhase.Preparing, DriftPhase.Settling, DriftPhase.Measuring, DriftPhase.Failed, DriftPhase.Idle
                 })
        {
            var page = await Front(At(phase));
            page.ShouldContain(none, Case.Sensitive, phase.ToString());
            page.ShouldNotContain(start, Case.Sensitive, phase.ToString());
        }
        (await Front(At(DriftPhase.Adjusting) with { ErrorArcminutes = 4 })).ShouldNotContain(none);
        (await Front(At(DriftPhase.Measuring) with { LastErrorArcminutes = 4 })).ShouldNotContain(none);
    }

    // ---- The bar on the page ----

    [Theory]
    [InlineData(DriftPhase.Measuring, "working", "hourglass", "status")]
    [InlineData(DriftPhase.Adjusting, "yourturn", "arrow", "status")]
    [InlineData(DriftPhase.Paused, "paused", "pause", "alert")]
    [InlineData(DriftPhase.Failed, "ended", "cross", "alert")]
    [InlineData(DriftPhase.Done, "done", "tick", "status")]
    public async Task The_bar_is_under_the_stages_with_its_kinds_class_icon_and_role(
        DriftPhase phase, string kind, string icon, string role)
    {
        var page = await Front(At(phase));

        var bar = await Bar(At(phase));
        (bar.Kind, bar.Icon, bar.Role).ShouldBe((kind, icon, role));
        page.IndexOf("class=\"drift-stages\"", StringComparison.Ordinal)
            .ShouldBeLessThan(page.IndexOf("class=\"drift-bar ", StringComparison.Ordinal));
        page.IndexOf("class=\"drift-bar ", StringComparison.Ordinal)
            .ShouldBeLessThan(page.IndexOf("class=\"drift-readout", StringComparison.Ordinal));
        page.ShouldNotContain("drift-phase");
        page.ShouldNotContain("drift-note");
        // Hidden from screen readers, and drawn: a name with no drawing of its own gives an empty picture.
        bar.Html.ShouldMatch("<svg class=\"icon \\w+\"[^>]*aria-hidden=\"true\"[^>]*>\\s*<path");
    }

    [Fact]
    public async Task The_five_icons_differ_in_shape()
    {
        var shapes = new List<string>();
        foreach (var phase in new[]
                 {
                     DriftPhase.Measuring, DriftPhase.Adjusting, DriftPhase.Paused, DriftPhase.Failed, DriftPhase.Done
                 })
            shapes.Add(Regex.Match((await Bar(At(phase))).Html, " d=\"([^\"]+)\"").Groups[1].Value);

        shapes.ShouldAllBe(s => s.Length > 0);
        shapes.Distinct().Count().ShouldBe(5);
    }

    [Fact]
    public async Task The_first_line_tells_the_kinds_apart_with_the_colour_gone()
    {
        (await Bar(At(DriftPhase.Paused))).Title.ShouldBe("Paused: nothing will move");
        (await Bar(At(DriftPhase.Failed))).Title.ShouldBe("Azimuth: the stage has stopped");
        (await Bar(At(DriftPhase.Failed, DriftStage.Altitude))).Title.ShouldBe("Altitude: the stage has stopped");
        (await Bar(At(DriftPhase.Done))).Title.ShouldBe("Azimuth is done");
        (await Bar(At(DriftPhase.AwaitingConfirm))).Title.ShouldBe("Press Slew if nothing is in the way");
        (await Bar(At(DriftPhase.Acquiring))).Title.ShouldBe("PHD2 is taking a new picture and finding a star");
    }

    // A live region that changed each second would be read out each second.
    [Fact]
    public async Task The_seconds_measured_are_not_in_the_bar()
    {
        var state = At(DriftPhase.Measuring) with { MeasureSeconds = 180, MeasuredSeconds = 41 };

        (await Front(state)).ShouldContain("41 of 180 s measured");
        (await Bar(state)).Html.ShouldBe((await Bar(state with { MeasuredSeconds = 42 })).Html);
    }

    [Fact]
    public void The_bar_and_the_mark_take_their_colours_from_the_theme()
    {
        var css = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", "app.css"));

        // Whole rules, which may run over several lines.
        var rules = Regex.Matches(css, @"^[^\r\n{}]*(\.drift-bar|\.drift-alignment button\.next)[^{}]*\{[^}]*\}",
            RegexOptions.Multiline).Select(m => m.Value).ToArray();

        rules.Length.ShouldBeGreaterThan(6);
        rules.ShouldAllBe(l => !Regex.IsMatch(l, "#[0-9a-fA-F]{3}|rgba?\\(|hsla?\\("));
        foreach (var level in new[] { "info", "warning", "error", "critical" })
            rules.ShouldContain(l => l.Contains($"var(--level-{level})"));
    }

    // ---- Done ----

    [Theory]
    [InlineData(DriftStage.Azimuth, false, DriftButton.StartAltitude, "Azimuth is done", "Press Start altitude next.")]
    [InlineData(DriftStage.Altitude, false, DriftButton.StartAzimuth, "Altitude is done", "Press Start azimuth next.")]
    [InlineData(DriftStage.Altitude, true, DriftButton.StartAzimuth, "Azimuth and altitude are done",
        "Turning the altitude knob can move azimuth a little. Press Start azimuth once more to check it.")]
    [InlineData(DriftStage.Azimuth, true, null, "Azimuth and altitude are done", "")] // it has been checked since
    public async Task A_stage_that_is_done_says_what_comes_after_it(
        DriftStage stage, bool both, DriftButton? next, string title, string note)
    {
        var state = At(DriftPhase.Done, stage) with
        {
            Azimuth = both || stage == DriftStage.Azimuth ? Finished : DriftStageState.None,
            Altitude = both || stage == DriftStage.Altitude ? Finished : DriftStageState.None
        };

        DriftCardView.NextButton(state).ShouldBe(next);
        var bar = await Bar(state);
        (bar.Title, bar.Note).ShouldBe((title, note));
    }

    // ---- As near as can be measured, which is finished too ----

    // The stage run last was stopped, and the other was done or stopped so before it.
    [Theory]
    [InlineData(DriftStage.Altitude, DriftStatus.Done, DriftStatus.AsNear)]
    [InlineData(DriftStage.Altitude, DriftStatus.AsNear, DriftStatus.AsNear)]
    [InlineData(DriftStage.Azimuth, DriftStatus.AsNear, DriftStatus.Done)]
    [InlineData(DriftStage.Azimuth, DriftStatus.AsNear, DriftStatus.AsNear)]
    public async Task With_a_stage_as_near_as_can_be_measured_and_the_other_finished_both_are_done(
        DriftStage last, DriftStatus azimuth, DriftStatus altitude)
    {
        var state = At(DriftPhase.Idle, last) with
        {
            LastErrorArcminutes = 3, Azimuth = new(azimuth, 3), Altitude = new(altitude, 3)
        };

        DriftCardView.BothDone(state).ShouldBeTrue();
        var page = await Front(state);
        var bar = await Bar(state);
        (bar.Kind, bar.Icon, bar.Title).ShouldBe(("done", "tick", "Azimuth and altitude are done"));
        // Turning the altitude knob can have moved azimuth; once azimuth was the last one run, it has been checked.
        bar.Note.ShouldBe(last == DriftStage.Azimuth ? ""
            : "Turning the altitude knob can move azimuth a little. Press Start azimuth once more to check it.");
        Marked(page).ShouldBe(last == DriftStage.Azimuth ? [] : ["Start azimuth"]);
        page.ShouldNotContain("Azimuth is not Done");
        page.ShouldNotContain("drift-readout ok", Case.Sensitive, "it is not under the target");
    }

    [Theory]
    [InlineData(DriftStage.Altitude, DriftStatus.AsNear, DriftStatus.Done)]
    [InlineData(DriftStage.Azimuth, DriftStatus.Done, DriftStatus.AsNear)]
    public async Task A_stage_done_after_one_as_near_as_can_be_measured_says_that_both_are_done(
        DriftStage stage, DriftStatus azimuth, DriftStatus altitude)
    {
        var state = At(DriftPhase.Done, stage) with
        {
            ErrorArcminutes = 1, Azimuth = new(azimuth, 1), Altitude = new(altitude, 1)
        };

        var bar = await Bar(state);
        (bar.Kind, bar.Title).ShouldBe(("done", "Azimuth and altitude are done"));
        DriftCardView.NextButton(state)
            .ShouldBe(stage == DriftStage.Azimuth ? null : DriftButton.StartAzimuth);
    }

    [Fact]
    public async Task With_azimuth_as_near_as_can_be_measured_altitude_comes_next_and_is_not_warned_of_azimuth()
    {
        var stopped = At(DriftPhase.Idle) with { LastErrorArcminutes = 3, Azimuth = Near };

        (await Bar(stopped)).Title.ShouldBe("Press Start altitude next: azimuth is done");
        Marked(await Front(stopped)).ShouldBe(["Start altitude"]);

        var altitude = At(DriftPhase.Measuring, DriftStage.Altitude);
        (await Front(altitude with { Azimuth = Near })).ShouldNotContain("Azimuth is not Done");
        (await Front(altitude)).ShouldContain("Azimuth is not Done");
    }

    [Theory]
    [InlineData("en-US", "As near as can be measured")]
    [InlineData("de-DE", "Näher lässt es sich nicht messen")]
    [InlineData("fr-FR", "On ne peut pas mesurer de plus près")]
    [InlineData("it-IT", "Più vicino di così non si può misurare")]
    [InlineData("zh-CN", "已到能测量的极限")]
    public async Task The_box_of_such_a_stage_says_so_in_each_language(string language, string words)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(language);

        var page = await Front(At(DriftPhase.Idle, DriftStage.Altitude) with { Azimuth = Finished, Altitude = Near });

        page.ShouldContain($"<p class=\"drift-status\">{words}</p>");
    }

    // ---- Under the target, but too noisy to count ----

    [Theory]
    [InlineData(DriftStage.Azimuth, null, "azimuth")]
    [InlineData(DriftStage.Azimuth, NudgeAdvice.KeepTurning, "azimuth")]
    [InlineData(DriftStage.Altitude, null, "altitude")]
    [InlineData(DriftStage.Altitude, NudgeAdvice.TurnOtherWay, "altitude")]
    public async Task A_figure_under_the_target_that_is_too_noisy_to_count_is_measured_again_with_no_turning(
        DriftStage stage, NudgeAdvice? advice, string knob)
    {
        var state = At(DriftPhase.Adjusting, stage) with
        {
            ErrorArcminutes = 1, Advice = advice, Note = DriftNote.Noisy,
            RefractionArcminutes = stage == DriftStage.Altitude ? 0.5 : null
        };

        var page = await Front(state);
        var bar = await Bar(state);
        (bar.Kind, bar.Title, bar.Note).ShouldBe(("yourturn",
            $"Press Measure again without turning the {knob} knob", "The line fits poorly: noisy. Measure longer."));
        Marked(page).ShouldBe(["Measure again"]);
        Tooltip(page).ShouldBe("Measure the drift again without turning a knob, to check the figure");
        page.ShouldContain("error 1.0′");
        page.ShouldNotContain("drift-readout ok", Case.Sensitive, "it is still to be checked");
        page.ShouldNotContain("drift-advice");
        // PHD2 has gone for a moment: the figure is no surer for that.
        (await Front(state with { Phase = DriftPhase.Paused, Note = DriftNote.ConnectionLost }))
            .ShouldNotContain("drift-readout ok");
    }

    // Poor seeing that lasts would else have it measured for ever, though Stop finishes the stage.
    [Theory]
    [InlineData(DriftStage.Azimuth, NudgeAdvice.AsNearAsMeasured, null)]
    [InlineData(DriftStage.Altitude, null, 1.5)] // lost in refraction
    public async Task A_figure_both_under_the_target_and_as_near_as_can_be_measured_offers_Stop(
        DriftStage stage, NudgeAdvice? advice, double? refraction)
    {
        var settings = Settings with { TargetAccuracyArcminutes = 4 };
        var state = At(DriftPhase.Adjusting, stage) with
        {
            ErrorArcminutes = 1, Advice = advice, Note = DriftNote.Noisy, RefractionArcminutes = refraction
        };
        DriftCardView.UnderTarget(state, settings).ShouldBeTrue();

        var page = await Front(state, settings);
        var bar = await Bar(state, settings);
        (bar.Kind, bar.Title).ShouldBe(("yourturn", "As near as this can measure: press Stop or Measure again"));
        Marked(page).ShouldBeEmpty("either button is right");
        Tooltip(page).ShouldBe("Measure the drift again without turning a knob, to check the figure");
        page.ShouldNotContain("drift-readout ok", Case.Sensitive, "the stage is not done");
    }

    [Theory]
    [InlineData(DriftStage.Azimuth, null, "azimuth")]
    [InlineData(DriftStage.Altitude, 1.5, "altitude")] // under it by itself, and over with refraction against it
    public async Task A_noisy_figure_over_the_target_still_has_its_knob_turned(
        DriftStage stage, double? refraction, string knob)
    {
        var state = At(DriftPhase.Adjusting, stage) with
        {
            ErrorArcminutes = refraction is null ? 3 : 1.9, RefractionArcminutes = refraction, Note = DriftNote.Noisy
        };

        (await Bar(state)).Title.ShouldBe($"Turn the {knob} knob a little, either way, then measure again");
        (await Bar(state with { Advice = NudgeAdvice.KeepTurning }))
            .Title.ShouldBe($"Turn the {knob} knob, then measure again");
        var page = await Front(state);
        Marked(page).ShouldBe(["Measure again"]);
        Tooltip(page).ShouldBe($"Measure the drift again after turning the {knob} knob, and compare");
    }

    // ---- Done, but to be checked ----

    // Measure again is greyed once a stage is done, so the note may not send anyone to it.
    [Theory]
    [InlineData(DriftStage.Azimuth, DriftButton.StartAzimuth, "Start azimuth")]
    [InlineData(DriftStage.Altitude, DriftButton.StartAltitude, "Start altitude")]
    public async Task A_stage_done_by_a_star_that_showed_too_little_is_worth_running_again(
        DriftStage stage, DriftButton next, string button)
    {
        var state = At(DriftPhase.Done, stage) with
        {
            Note = DriftNote.StarShowsTooLittle, Azimuth = Finished, Altitude = Finished
        };

        DriftCardView.NextButton(state).ShouldBe(next);
        var bar = await Bar(state);
        (bar.Kind, bar.Icon).ShouldBe(("yourturn", "arrow"));
        bar.Title.ShouldBe($"{(stage == DriftStage.Azimuth ? "Azimuth" : "Altitude")}: done, but check it");
        bar.Note.ShouldContain($"Press {button} again");
        bar.Note.ShouldNotContain("Measure again");
    }

    [Theory]
    [InlineData(DriftStage.Azimuth, "azimuth")]
    [InlineData(DriftStage.Altitude, "altitude")]
    public async Task While_the_knob_waits_after_such_a_star_the_bar_says_not_to_turn_that_stages_knob(
        DriftStage stage, string knob)
    {
        var bar = await Bar(At(DriftPhase.Adjusting, stage) with { Note = DriftNote.StarShowsTooLittle });

        bar.Title.ShouldBe($"Press Measure again without turning the {knob} knob");
        bar.Note.ShouldEndWith(
            $" Do not turn the {knob} knob by it: Measure again slews to a fresh star.");
    }

    // ---- The knob to turn ----

    [Theory]
    [InlineData(DriftStage.Azimuth, "Turn the azimuth knob a little, either way, then measure again")]
    [InlineData(DriftStage.Altitude, "Turn the altitude knob a little, either way, then measure again")]
    public async Task After_a_stages_first_result_its_knob_is_to_be_turned_either_way(DriftStage stage, string words) =>
        (await Bar(At(DriftPhase.Adjusting, stage) with { ErrorArcminutes = 6 })).Title.ShouldBe(words);

    [Theory]
    [InlineData(DriftStage.Azimuth, "Turn the azimuth knob, then measure again")]
    [InlineData(DriftStage.Altitude, "Turn the altitude knob, then measure again")]
    public async Task After_a_later_result_the_bar_names_the_knob_and_leaves_the_way_to_the_advice(
        DriftStage stage, string words)
    {
        foreach (var advice in Enum.GetValues<NudgeAdvice>().Except([NudgeAdvice.AsNearAsMeasured]))
            (await Bar(At(DriftPhase.Adjusting, stage) with { ErrorArcminutes = 6, Advice = advice }))
                .Title.ShouldBe(words, advice.ToString());
        // Measure again has just been pressed: the figure is the last one, and the way to turn has gone with it.
        (await Bar(At(DriftPhase.Adjusting, stage) with { LastErrorArcminutes = 6 })).Title.ShouldBe(words);
    }

    // The bar and the words beside the figure must not disagree: here those say to stop, or say no way to turn.
    [Theory]
    [InlineData(DriftStage.Azimuth)]
    [InlineData(DriftStage.Altitude)]
    public async Task A_figure_as_near_as_can_be_measured_turns_nothing_and_marks_neither_button(DriftStage stage)
    {
        var state = At(DriftPhase.Adjusting, stage) with { ErrorArcminutes = 3 };
        DriftState[] near =
        [
            state with { Advice = NudgeAdvice.AsNearAsMeasured },
            state with { RefractionArcminutes = 3 }, // a first result
            state with { RefractionArcminutes = 3.9, Advice = NudgeAdvice.TurnOtherWay }
        ];
        foreach (var at in near)
        {
            var page = await Front(at);
            var bar = await Bar(at);
            (bar.Kind, bar.Title).ShouldBe(
                ("yourturn", "As near as this can measure: press Stop or Measure again"), at.ToString());
            Marked(page).ShouldBeEmpty("either button is right");
            page.ShouldNotContain("the other way");
            Tooltip(page).ShouldBe("Measure the drift again without turning a knob, to check the figure");
        }

        // More than refraction can read as: there is something to turn again.
        var over = state with { RefractionArcminutes = 2.9 };
        (await Bar(over)).Title.ShouldStartWith($"Turn the {stage.ToString().ToLowerInvariant()} knob a little");
        Marked(await Front(over)).ShouldBe(["Measure again"]);
    }

    // Its figure is not to be trusted, however small it is: a fresh star comes first.
    [Theory]
    [InlineData(DriftStage.Azimuth)]
    [InlineData(DriftStage.Altitude)]
    public async Task After_a_star_that_showed_too_little_measuring_again_is_with_a_fresh_star(DriftStage stage)
    {
        var state = At(DriftPhase.Adjusting, stage) with
        {
            Note = DriftNote.StarShowsTooLittle, ErrorArcminutes = 3, RefractionArcminutes = 4
        };

        var page = await Front(state);

        Tooltip(page).ShouldBe("Measure the drift again with a fresh star");
        Marked(page).ShouldBe(["Measure again"]);
        (await Bar(state)).Title.ShouldStartWith("Press Measure again without turning");
        Tooltip(await Front(state with { Phase = DriftPhase.Idle }))
            .ShouldBe("Measure the drift again after turning the knob, and compare");
    }

    private static string Tooltip(string page) =>
        Regex.Match(page, "<button\\b[^>]*title=\"([^\"]*)\"[^>]*>\\s*Measure again\\s*</button>").Groups[1].Value;

    [Theory]
    [InlineData(NudgeAdvice.KeepTurning, "keep turning the {0} knob this way")]
    [InlineData(NudgeAdvice.TurnOtherWay, "turn the {0} knob the other way")]
    [InlineData(NudgeAdvice.Unclear, "no clear change: turn the {0} knob a little more, then measure again")]
    [InlineData(NudgeAdvice.Overshot, "you have gone past: turn the {0} knob back a little")]
    [InlineData(NudgeAdvice.AsNearAsMeasured,
        "as near as this measurement can tell: measure again, or stop here")] // turns nothing
    public async Task Each_advice_names_the_knob_of_the_stage_running(NudgeAdvice advice, string words)
    {
        foreach (var (stage, knob) in new[] { (DriftStage.Azimuth, "azimuth"), (DriftStage.Altitude, "altitude") })
        {
            var page = await Front(At(DriftPhase.Adjusting, stage) with { ErrorArcminutes = 6, Advice = advice });

            Regex.Match(page, "<span class=\"drift-advice\"> — (.*?)</span>").Groups[1].Value
                .ShouldBe(string.Format(CultureInfo.InvariantCulture, words, knob));
        }
    }

    [Theory]
    [InlineData(DriftStage.Azimuth, "Measure the drift again after turning the azimuth knob, and compare")]
    [InlineData(DriftStage.Altitude, "Measure the drift again after turning the altitude knob, and compare")]
    public async Task The_measure_again_tooltip_names_the_knob_only_while_its_stage_runs(DriftStage stage, string words)
    {
        const string neither = "Measure the drift again after turning the knob, and compare";

        Tooltip(await Front(At(DriftPhase.Adjusting, stage))).ShouldBe(words);
        Tooltip(await Front(At(DriftPhase.Measuring, stage))).ShouldBe(words);
        foreach (var state in new[]
                 {
                     new DriftState(), At(DriftPhase.Idle, stage), At(DriftPhase.Done, stage),
                     At(DriftPhase.Failed, stage), At(DriftPhase.Adjusting, stage) with { Ending = true }
                 })
            Tooltip(await Front(state)).ShouldBe(neither, state.Phase.ToString());
    }

    // One word for the knob in each language, wherever a text is for one stage.
    [Theory]
    [InlineData("", "azimuth knob", "altitude knob")]
    [InlineData("de-DE", "Azimutschraube", "Höhenschraube")]
    [InlineData("fr-FR", "vis d’azimut", "vis de hauteur")]
    [InlineData("it-IT", "manopola dell’azimut", "manopola dell’altezza")]
    [InlineData("zh-CN", "方位角调节螺丝", "高度调节螺丝")]
    public void Each_text_for_one_stage_names_its_knob_in_every_language(
        string language, string azimuth, string altitude)
    {
        var said = DriftTexts(language);
        string[] names =
        [
            "DriftPhaseAdjusting", "DriftPhaseAdjustingFirst", "DriftBarMeasureFresh", "HintDriftMeasureAgain",
            "DriftNoteStarShowsTooLittle", "DriftAdviceKeepTurning", "DriftAdviceTurnOtherWay", "DriftAdviceUnclear",
            "DriftAdviceOvershot"
        ];
        foreach (var name in names)
        {
            said.ShouldContainKey(name + "Azimuth");
            said[name + "Azimuth"].ShouldContain(azimuth, Case.Sensitive, name);
            said[name + "Azimuth"].ShouldNotContain(altitude, Case.Sensitive, name);
            said[name + "Altitude"].ShouldContain(altitude, Case.Sensitive, name);
            said[name + "Altitude"].ShouldNotContain(azimuth, Case.Sensitive, name);
        }
    }

    [Fact]
    public void The_drift_alignment_text_says_knob_and_never_adjuster()
    {
        var said = DriftTexts("");
        said.Count.ShouldBeGreaterThan(100);
        said.Where(t => t.Value.Contains("adjuster", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Key).ShouldBeEmpty();

        var section = HelpSection("En", "Drift alignment");
        section.ShouldContain("knob");
        section.ShouldNotContain("adjuster");
    }

    [Fact]
    public void The_help_says_when_to_turn_nothing()
    {
        HelpSection("En", "Drift alignment").ShouldContain("Turn nothing when the card says so");
        var said = DriftTexts("");
        said["DriftHelpMeasureAgain"].ShouldContain("press it without turning anything");
        said["DriftStep5"].ShouldContain("turn no more");
        said["TourDriftButtonsBody"].ShouldContain("Unless the bar says otherwise");
        said["TourDriftBarBody"].ShouldContain("When one button comes next");
    }

    // The words the box shows, as the texts that speak of them quote them, and never cut or put another way.
    [Theory]
    [InlineData("", "En", "Drift alignment")]
    [InlineData("de-DE", "De", "Driftmethode")]
    [InlineData("fr-FR", "Fr", null)]
    [InlineData("it-IT", "It", null)]
    [InlineData("zh-CN", "Zh", null)]
    public void What_Stop_gives_a_figure_as_near_as_can_be_measured_is_said_where_Stop_is(
        string language, string help, string? heading)
    {
        var said = DriftTexts(language);
        said.ShouldContainKey("DriftStatusAsNear");
        var status = said["DriftStatusAsNear"];

        foreach (var name in new[] { "DriftRefraction", "DriftHelpStages", "DriftStep6" })
            said[name].ShouldContain(status, Case.Sensitive, name);
        // A whole sentence in these: bare among other words it would read as a remark.
        var marked = language switch
        {
            "de-DE" => $"„{status}“", "fr-FR" => $"« {status} »", "it-IT" => $"«{status}»", _ => status
        };
        said["DriftHelpStages"].ShouldContain(marked);
        said["DriftStep6"].ShouldContain(marked);
        var section = heading is null
            ? File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Help", $"Help{help}.razor"))
            : HelpSection(help, heading);
        Regex.Matches(section, $"<strong>{Regex.Escape(status)}</strong>").Count.ShouldBe(2, "each stage's step");
    }

    // Stop there gives no such thing, and the figure is not one to go by.
    [Fact]
    public async Task After_a_star_that_showed_too_little_nothing_says_to_press_Stop_for_refraction()
    {
        var state = At(DriftPhase.Adjusting, DriftStage.Altitude) with
        {
            ErrorArcminutes = 3, RefractionArcminutes = 4
        };

        (await Front(state)).ShouldContain("press Stop there, and it shows As near as can be measured.");
        (await Front(state with { Note = DriftNote.StarShowsTooLittle })).ShouldNotContain("press Stop there");
        // The note is of PHD2 while it is gone, whatever the star showed.
        (await Front(state with { Phase = DriftPhase.Paused, Note = DriftNote.ConnectionLost }))
            .ShouldNotContain("press Stop there");
    }

    // The mount's tracking is another thing, and goes on.
    [Fact]
    public void The_German_help_calls_PHD2s_guiding_Guiding()
    {
        var section = HelpSection("De", "Driftmethode");
        section.ShouldContain("das Guiding gestoppt wird");
        section.ShouldNotMatch("Deklinations-?[Nn]achführung");
    }

    private static string HelpSection(string language, string heading)
    {
        var help = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Help", $"Help{language}.razor"));
        return Regex.Match(help, $"<h3>{heading}</h3>(.*?)</ol>", RegexOptions.Singleline).Groups[1].Value;
    }

    // The drift alignment's own strings, by their names.
    private static Dictionary<string, string> DriftTexts(string language) =>
        new System.Resources.ResourceManager(typeof(Strings))
            .GetResourceSet(CultureInfo.GetCultureInfo(language), createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .Where(e => Regex.IsMatch((string)e.Key, "^(Hint|Tip|Tour)?Drift"))
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);

    // ---- The messages ----

    [Fact]
    public void Every_note_is_one_that_ends_a_stage_or_pauses_it_or_neither() =>
        Endings.Concat(Pauses).Concat(Others).Order().ShouldBe(Enum.GetValues<DriftNote>().Order());

    [Theory]
    [InlineData(DriftStage.Azimuth, "Start azimuth", "Start altitude")]
    [InlineData(DriftStage.Altitude, "Start altitude", "Start azimuth")]
    public async Task Every_message_of_a_stage_that_has_ended_says_to_press_its_own_start_button(
        DriftStage stage, string own, string other)
    {
        foreach (var note in Endings)
        {
            var said = (await Bar(Ended(note, stage))).Note;

            said.ShouldEndWith($"ress {own} to try again.", Case.Sensitive, $"{note}: {said}");
            said.ShouldNotContain(other, Case.Sensitive, note.ToString());
            said.ShouldNotContain("{", Case.Sensitive, note.ToString());
            // More than what happened and the button: what to see to first. The owner's sentence and a fault of our
            // own have nothing to see to.
            if (note is not (DriftNote.PhdGuidingStopped or DriftNote.Unexpected))
                said.ShouldMatch(", then press|\\. Then press", note.ToString());
        }
    }

    [Theory]
    [InlineData(DriftStage.Azimuth, "Guiding was stopped in PHD2. Press Start azimuth to try again.")]
    [InlineData(DriftStage.Altitude, "Guiding was stopped in PHD2. Press Start altitude to try again.")]
    public async Task Guiding_stopped_in_PHD2_is_said_in_the_owners_words(DriftStage stage, string words)
    {
        var bar = await Bar(Ended(DriftNote.PhdGuidingStopped, stage));

        (bar.Note, bar.Detail).ShouldBe((words, ""));
    }

    [Theory]
    [InlineData(DriftNote.PhdNotSettled, "PHD2 tried 3 times and could not hold a star steady.")]
    [InlineData(DriftNote.PhdNoPicture, "PHD2 took no new picture.")]
    [InlineData(DriftNote.PhdNoStar, "PHD2 found no star.")]
    [InlineData(DriftNote.PhdFailed, "PHD2 could not do what it was asked: what it said.")]
    public async Task Each_way_PHD2_can_fail_has_words_of_its_own(DriftNote note, string begins)
    {
        var bar = await Bar(Ended(note, DriftStage.Azimuth));

        bar.Note.ShouldStartWith(begins);
        // PHD2's own reason, which may be in another language, is kept as the smaller line.
        bar.Detail.ShouldBe(note == DriftNote.PhdNotSettled ? "Details: what it said" : "");
    }

    [Fact]
    public async Task A_detail_with_its_own_full_stop_does_not_give_two()
    {
        var state = Ended(DriftNote.TargetRefused, DriftStage.Azimuth) with { Detail = "The mount is parked." };

        (await Bar(state)).Note.ShouldStartWith("The mount will not slew to that star: The mount is parked. ");
    }

    [Theory]
    [InlineData(DriftStage.Azimuth)]
    [InlineData(DriftStage.Altitude)]
    public async Task A_stage_paused_for_a_calibration_says_to_make_one_in_PHD2_and_that_it_goes_on_by_itself(
        DriftStage stage)
    {
        var state = At(DriftPhase.Paused, stage) with { Note = DriftNote.NoCalibration };

        var bar = await Bar(state);

        (bar.Kind, bar.Icon, bar.Title).ShouldBe(("paused", "pause", "Paused: nothing will move"));
        bar.Note.ShouldBe("PHD2 is back, but it is not calibrated yet. Calibrate it in PHD2 with the mount left "
                          + "where it points: slewing it ends the stage. "
                          + "The stage goes on by itself when PHD2 is calibrated.");
        Marked(await Front(state)).ShouldBeEmpty("there is nothing to press here");
    }

    // Said also when PHD2 is in the middle of a calibration.
    [Theory]
    [InlineData(DriftStage.Azimuth, "Start azimuth")]
    [InlineData(DriftStage.Altitude, "Start altitude")]
    public async Task A_stage_ended_for_want_of_a_calibration_says_to_make_one_or_let_it_finish(
        DriftStage stage, string button) =>
        (await Bar(Ended(DriftNote.PhdNotCalibrated, stage))).Note.ShouldBe(
            "PHD2 is not calibrated yet, and GS.Mounts never asks it to calibrate. "
            + $"Calibrate it in PHD2, or let it finish, then press {button} to try again.");

    // The detail of a PHD2 that could not be reached names its computer, and was not shown before.
    [Fact]
    public async Task The_name_of_PHD2s_computer_is_not_shown()
    {
        var state = Ended(DriftNote.PhdNotRunning, DriftStage.Azimuth) with
        {
            Detail = "PHD2 at somewhere:4400 did not answer"
        };

        (await Front(state)).ShouldNotContain("somewhere");
    }

    // ---- A further try ----

    [Theory]
    [InlineData(DriftPhase.Acquiring, "Finding a star again")]
    [InlineData(DriftPhase.Settling, "PHD2 is settling on the star")]
    public async Task A_further_try_is_said_with_its_number(DriftPhase phase, string title)
    {
        var first = await Bar(At(phase) with { SettleTry = 1, SettleTries = 3 });
        var second = await Bar(At(phase) with { SettleTry = 2, SettleTries = 3 });

        first.Note.ShouldBe("");
        (second.Kind, second.Title, second.Note).ShouldBe(
            ("working", title, "PHD2 has not settled on a star yet. This is try 2 of 3."));
    }

    // ---- The button to press next ----

    [Theory]
    [InlineData(DriftPhase.AwaitingConfirm, DriftStage.Azimuth, DriftButton.Slew, "Slew")]
    [InlineData(DriftPhase.Adjusting, DriftStage.Altitude, DriftButton.MeasureAgain, "Measure again")]
    [InlineData(DriftPhase.Failed, DriftStage.Azimuth, DriftButton.StartAzimuth, "Start azimuth")]
    [InlineData(DriftPhase.Failed, DriftStage.Altitude, DriftButton.StartAltitude, "Start altitude")]
    [InlineData(DriftPhase.Idle, DriftStage.Altitude, DriftButton.StartAzimuth, "Start azimuth")]
    [InlineData(DriftPhase.Preparing, DriftStage.Azimuth, null, null)]
    [InlineData(DriftPhase.Slewing, DriftStage.Azimuth, null, null)]
    [InlineData(DriftPhase.Acquiring, DriftStage.Azimuth, null, null)]
    [InlineData(DriftPhase.Settling, DriftStage.Azimuth, null, null)]
    [InlineData(DriftPhase.Measuring, DriftStage.Azimuth, null, null)]
    [InlineData(DriftPhase.Reporting, DriftStage.Azimuth, null, null)]
    [InlineData(DriftPhase.Paused, DriftStage.Azimuth, null, null)]
    public async Task One_button_at_most_is_marked_as_the_next(
        DriftPhase phase, DriftStage stage, DriftButton? next, string? words)
    {
        var state = At(phase, stage);

        DriftCardView.NextButton(state).ShouldBe(next);
        Marked(await Front(state)).ShouldBe(words is null ? [] : [words]);
    }

    [Theory]
    [InlineData(DriftPhase.Failed)]
    [InlineData(DriftPhase.Done)]
    [InlineData(DriftPhase.Idle)]
    public async Task A_greyed_button_is_not_marked(DriftPhase phase)
    {
        var state = At(phase) with { Ending = true };

        DriftCardView.NextButton(state).ShouldBeNull();
        Marked(await Front(state)).ShouldBeEmpty();
        Marked(await Front(state with { Ending = false })).Length.ShouldBe(1);
    }

    [Fact]
    public void No_slew_is_marked_before_its_question_is_shown() =>
        DriftCardView.NextButton(new DriftState { Phase = DriftPhase.AwaitingConfirm }).ShouldBeNull();

    // ---- Reading the page ----

    private sealed record Shown(
        string Kind, string Role, string Icon, string Title, string Note, string Detail, string Wait, string Html);

    private static async Task<Shown> Bar(DriftState state, DriftSettings? settings = null)
    {
        var page = await Front(state, settings);
        var bar = Regex.Matches(page, "<div class=\"drift-bar (\\w+)\" role=\"(\\w+)\">(.*?)</div>\\s*</div>",
            RegexOptions.Singleline).ShouldHaveSingleItem();
        string Line(string name) =>
            Regex.Match(bar.Value, $"<p class=\"drift-bar-{name}\">(.*?)</p>", RegexOptions.Singleline).Groups[1].Value;
        return new Shown(bar.Groups[1].Value, bar.Groups[2].Value,
            Regex.Match(bar.Value, "<svg class=\"icon (\\w+)\"").Groups[1].Value,
            Line("title"), Line("note"), Line("detail"), Line("wait"), bar.Value);
    }

    // The words of every button marked; one that is greyed fails the test.
    private static string[] Marked(string page) =>
    [
        .. Regex.Matches(page, "<button\\b([^>]*)>\\s*([^<]*?)\\s*</button>")
            .Where(b => Regex.IsMatch(b.Groups[1].Value, "class=\"[^\"]*\\bnext\\b"))
            .Select(b => Regex.IsMatch(b.Groups[1].Value, "\\bdisabled\\b") ? "greyed" : b.Groups[2].Value)
    ];

    private static async Task<string> Front(DriftState state, DriftSettings? settings = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<IJSRuntime>(new NoScript());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var with = ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["State"] = state, ["Settings"] = settings ?? Settings, ["Slot"] = 1
        });
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<DriftFront>(with)).ToHtmlString()));
    }

    private static string Root()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        return folder;
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }
}
