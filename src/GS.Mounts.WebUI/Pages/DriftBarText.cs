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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Localization;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.Localization;

namespace GS.Mounts.WebUI.Pages;

/// <summary>
/// The words of the drift card's message bar: where the stage is or what to do, then why and what to do about it.
/// </summary>
public static class DriftBarText
{
    /// <summary>The first line.</summary>
    public static string Title(IStringLocalizer<Strings> text, DriftState state, DriftSettings settings)
    {
        var again = state.Note == DriftNote.StarShowsTooLittle;
        return state.Phase switch
        {
            _ when DriftCardView.PuttingBack(state) => text["DriftBarPuttingBack"],
            // Ahead of both being done: this one is to be run again first.
            DriftPhase.Done when again => text["DriftBarDoneCheck", Stage(text, state)],
            DriftPhase.Idle when DriftCardView.BothDone(state) => text["DriftBarBothDone"],
            DriftPhase.Idle when state.Azimuth.Finished =>
                text["DriftBarAltitudeNext", Button(text, DriftButton.StartAltitude)],
            DriftPhase.Idle => text["DriftPhaseIdle", Button(text, DriftButton.StartAzimuth)],
            DriftPhase.AwaitingConfirm => text["DriftPhaseAwaitingConfirm", Button(text, DriftButton.Slew)],
            DriftPhase.Acquiring when state.SettleTry > 1 => text["DriftBarFindingAgain"],
            // The figure is no ground for turning a knob, and the note under this says why.
            DriftPhase.Adjusting when again || DriftCardView.UnderTargetButNotDone(state, settings) =>
                text[DriftCardView.ForStage("DriftBarMeasureFresh", state.Stage),
                    Button(text, DriftButton.MeasureAgain)],
            DriftPhase.Adjusting when state.AsNearAsCanBeMeasured =>
                text[DriftCardView.PhaseKey(state), text["Stop"], Button(text, DriftButton.MeasureAgain)],
            DriftPhase.Done when DriftCardView.BothDone(state) => text["DriftBarBothDone"],
            DriftPhase.Done or DriftPhase.Failed => text[DriftCardView.PhaseKey(state), Stage(text, state)],
            _ => text[DriftCardView.PhaseKey(state)]
        };
    }

    /// <summary>The second line, or null when the first says it all.</summary>
    public static string? Note(IStringLocalizer<Strings> text, DriftState state)
    {
        if (DriftCardView.PuttingBack(state)) return null;
        if (state is { Phase: DriftPhase.Acquiring or DriftPhase.Settling, SettleTry: > 1 })
            return text["DriftBarTry", state.SettleTry, state.SettleTries];
        // What the last report said is of the reading before, and is no longer to be acted on.
        if (DriftCardView.BarKind(state) == DriftBarKind.Working) return null;
        if (DriftCardView.DoneOnAStarThatShowedTooLittle(state))
            return text["DriftBarDoneShowsLittle", Start(text, state)];
        if (DriftCardView.NoteKey(state.Note, state.Stage) is { } key)
            return state.Note switch
            {
                // The detail comes with or without its full stop, and the text goes on after it.
                DriftNote.PhdFailed or DriftNote.TargetRefused or DriftNote.SlewFailed or DriftNote.Unexpected =>
                    text[key, (state.Detail ?? "").TrimEnd('.', ' '), Start(text, state)],
                // Rounded apart, so that the time left always reads as the shorter.
                DriftNote.NoRoomBeforeLimit =>
                    text[key, Math.Floor(state.LimitMinutes), Math.Ceiling(state.StageMinutes), Start(text, state)],
                DriftNote.PhdNotSettled => text[key, state.SettleTries, Start(text, state)],
                _ => text[key, Start(text, state)]
            };
        if (DriftCardView.BarKind(state) != DriftBarKind.Done || DriftCardView.NextStart(state) is not { } next)
            return null;
        return text[DriftCardView.BothDone(state) ? "DriftBarOnceMore" : "DriftBarNext", Button(text, next)];
    }

    /// <summary>
    /// The last, smaller line, or null: why PHD2 did not settle, in its own words, which may be in another language.
    /// No other note's detail is shown here, since one may name the computer PHD2 is on.
    /// </summary>
    public static string? Detail(IStringLocalizer<Strings> text, DriftState state) =>
        state is { Note: DriftNote.PhdNotSettled, Detail: { } detail } ? text["DriftBarDetail", detail].Value : null;

    /// <summary>
    /// That PHD2 is still being put back, as the last line under the message of a stage that is done or has failed, or
    /// null: until that is over the button the message names cannot be pressed.
    /// </summary>
    public static string? Wait(IStringLocalizer<Strings> text, DriftState state) =>
        state.Ending && !DriftCardView.PuttingBack(state) ? text["DriftBarPuttingBack"].Value : null;

    // Named by its own words, so that what is said to press is what the button says.
    private static string Button(IStringLocalizer<Strings> text, DriftButton button) =>
        text[DriftCardView.ButtonKey(button)];

    // The Start button of the stage that ran.
    private static string Start(IStringLocalizer<Strings> text, DriftState state) =>
        Button(text, DriftCardView.StartOf(state.Stage));

    private static string Stage(IStringLocalizer<Strings> text, DriftState state) =>
        text[state.Stage == DriftStage.Altitude ? "DriftAltitude" : "DriftAzimuth"];
}
