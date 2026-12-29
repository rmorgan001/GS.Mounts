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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The drift plot as it is drawn: the points and the fitted line in the plot's own units, and its axes.</summary>
/// <param name="Points">Seconds and arc seconds of each sample shown.</param>
/// <param name="Line">The fitted line's two ends, or null with no fit.</param>
/// <param name="FromSeconds">The left edge of the plot.</param>
/// <param name="ToSeconds">The right edge.</param>
/// <param name="LowArcseconds">The bottom edge.</param>
/// <param name="HighArcseconds">The top edge.</param>
public sealed record DriftPlotView(
    IReadOnlyList<(double X, double Y)> Points, ((double X, double Y) From, (double X, double Y) To)? Line,
    double FromSeconds, double ToSeconds, double LowArcseconds, double HighArcseconds)
{
    /// <summary>The plot for a state, with the settings' window.</summary>
    public static DriftPlotView Of(DriftState state, DriftSettings settings)
    {
        var all = state.Samples;
        var last = all.Count > 0 ? all[^1].Seconds : 0;
        // A window of the latest minutes, or the whole measurement; the right edge is where a measurement ends, so
        // the plot fills as it goes.
        var window = settings.PlotWindowMinutes * 60;
        var from = window > 0 ? Math.Max(0, last - window) : 0;
        var to = window > 0 ? Math.Max(from + window, last) : Math.Max(Math.Max(state.MeasureSeconds, last), 10);
        var shown = all.Where(s => s.Seconds >= from).ToList();
        (double X, double Y)[] points = [.. shown.Select(s => (s.Seconds, s.Arcseconds))];
        ((double, double), (double, double))? line = null;
        if (state.Fit is { } fit && points.Length > 1)
        {
            var (a, b) = (Math.Max(from, shown[0].Seconds), shown[^1].Seconds);
            line = ((a, fit.At(a)), (b, fit.At(b)));
        }
        var ys = points.Select(p => p.Y).Concat(line is { } l ? [l.Item1.Item2, l.Item2.Item2] : []).ToList();
        // At least a few arc seconds either way, so a flat line is not stretched into a mountain, and the zero kept in.
        var (low, high) = ys.Count == 0 ? (-2.0, 2.0) : (Math.Min(ys.Min(), 0), Math.Max(ys.Max(), 0));
        var pad = Math.Max((high - low) * 0.1, 1);
        return new DriftPlotView(points, line, from, to, low - pad, high + pad);
    }

    /// <summary>A point's place across a drawing of the given size.</summary>
    public (double X, double Y) At(double seconds, double arcseconds, double width, double height) =>
        (ToSeconds > FromSeconds ? (seconds - FromSeconds) / (ToSeconds - FromSeconds) * width : 0,
         HighArcseconds > LowArcseconds ? (HighArcseconds - arcseconds) / (HighArcseconds - LowArcseconds) * height : height / 2);
}

/// <summary>What the card's message bar is about: each kind has its own icon, colour and way of saying it.</summary>
public enum DriftBarKind
{
    /// <summary>The stage goes on by itself.</summary>
    Working,
    /// <summary>It waits for the person.</summary>
    YourTurn,
    /// <summary>It waits for PHD2, and nothing moves.</summary>
    Paused,
    /// <summary>It could not go on.</summary>
    Ended,
    /// <summary>The error is under the target accuracy.</summary>
    Done
}

/// <summary>The buttons of the card that can be the one to press next. Stop never is.</summary>
public enum DriftButton
{
    /// <summary>Start azimuth.</summary>
    StartAzimuth,
    /// <summary>Start altitude.</summary>
    StartAltitude,
    /// <summary>Slew, which answers the question before a slew.</summary>
    Slew,
    /// <summary>Measure again.</summary>
    MeasureAgain
}

/// <summary>What the drift card says and allows, worked out from the state the server gives it.</summary>
public static class DriftCardView
{
    /// <summary>A stage may be started: nothing is running or waiting, and the last stage has done with PHD2.</summary>
    public static bool CanStart(DriftState state) => !state.Running && !state.Ending;

    /// <summary>The knob has been turned and the stage, which nobody has stopped, can measure again.</summary>
    public static bool CanMeasureAgain(DriftState state) => state is { Phase: DriftPhase.Adjusting, Ending: false };

    /// <summary>
    /// The stage was stopped and has nothing more to say, but PHD2 is still being put back as it was. One that is done
    /// or has failed says that instead.
    /// </summary>
    public static bool PuttingBack(DriftState state) =>
        state.Ending && state.Phase is not (DriftPhase.Done or DriftPhase.Failed);

    /// <summary>A stage is running, waiting for a confirmation or paused, so Stop ends it.</summary>
    public static bool CanStop(DriftState state) => state.Running;

    /// <summary>The slew is waiting for the person to confirm it.</summary>
    public static bool Confirming(DriftState state) =>
        state is { Phase: DriftPhase.AwaitingConfirm, Target: not null, Ending: false };

    /// <summary>
    /// The error that stands now. While a stopped stage is put back there is none: its figure is then the last one.
    /// </summary>
    public static double? PresentError(DriftState state) => PuttingBack(state) ? null : state.ErrorArcminutes;

    /// <summary>The last figure there is, for when none stands now.</summary>
    public static double? LastError(DriftState state) => state.ErrorArcminutes ?? state.LastErrorArcminutes;

    /// <summary>The readout is green: the stage is done, by a figure that need not be checked.</summary>
    public static bool ShownAsGood(DriftState state, DriftSettings settings) =>
        state.Phase == DriftPhase.Done && UnderTarget(state, settings) && !DoneOnAStarThatShowedTooLittle(state);

    /// <summary>The error is known and under the target accuracy.</summary>
    public static bool UnderTarget(DriftState state, DriftSettings settings) =>
        state.ErrorArcminutes is { } error
        && error + (state.RefractionArcminutes ?? 0) < settings.TargetAccuracyArcminutes;

    /// <summary>
    /// The stage waits for the knob with a figure under the target, which was too noisy to end it: there is nothing to
    /// turn, and the figure is to be measured again.
    /// </summary>
    public static bool UnderTargetButNotDone(DriftState state, DriftSettings settings) =>
        state.Phase == DriftPhase.Adjusting && UnderTarget(state, settings);

    /// <summary>
    /// Which way to turn is worth saying: not once under the target, nor once the figure is as small as refraction
    /// lets it be told, nor of a stage that has been stopped.
    /// </summary>
    public static bool Advises(DriftState state, DriftSettings settings) =>
        state.Advice is not null && !PuttingBack(state) && !UnderTarget(state, settings) && !state.LostInRefraction;

    /// <summary>A stage's last error, as the panel shows it, or null before there is one.</summary>
    public static string? Error(DriftStageState stage) => stage.ErrorArcminutes is { } e ? Arcminutes(e) : null;

    /// <summary>Arc minutes to a tenth, in the person's culture.</summary>
    public static string Arcminutes(double value) => value.ToString("0.0", CultureInfo.CurrentCulture);

    /// <summary>Hours as hours, minutes and seconds.</summary>
    public static string Hms(double hours) =>
        TimeSpan.FromHours(((hours % 24) + 24) % 24).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// The resource key of the words for the phase. While adjusting they name the stage's knob, and after a result with
    /// nothing before it to be compared with, they say that it may be turned either way. With the figure as near as can
    /// be measured they turn nothing.
    /// </summary>
    public static string PhaseKey(DriftState state) =>
        state.Phase != DriftPhase.Adjusting ? "DriftPhase" + state.Phase
        : state.AsNearAsCanBeMeasured ? "DriftPhaseAdjustingAsNear"
        : ForStage(NothingToCompare(state) ? "DriftPhaseAdjustingFirst" : "DriftPhaseAdjusting", state.Stage);

    // The figure stands and came with no advice. Once Measure again is pressed the advice goes too, but the figure is
    // then the last one.
    private static bool NothingToCompare(DriftState state) =>
        state.Advice is null && state.LastErrorArcminutes is null;

    /// <summary>
    /// The key of a text that names the knob to turn: each stage has a sentence of its own, since the knob's name
    /// cannot be dropped into one sentence in every language.
    /// </summary>
    public static string ForStage(string key, DriftStage? stage) =>
        key + (stage == DriftStage.Altitude ? "Altitude" : "Azimuth");

    /// <summary>The key for a note, or null when there is nothing to say.</summary>
    public static string? NoteKey(DriftNote note, DriftStage? stage) => note switch
    {
        DriftNote.None => null,
        DriftNote.StarShowsTooLittle => ForStage("DriftNote" + note, stage),
        _ => "DriftNote" + note
    };

    /// <summary>The key for a nudge answer.</summary>
    public static string AdviceKey(NudgeAdvice advice, DriftStage? stage) =>
        // The one that turns nothing names no knob.
        advice == NudgeAdvice.AsNearAsMeasured ? "DriftAdvice" + advice : ForStage("DriftAdvice" + advice, stage);

    /// <summary>
    /// The key of Measure again's tooltip, which names the knob while a stage runs, unless none is to be turned.
    /// </summary>
    public static string MeasureAgainHintKey(DriftState state, DriftSettings settings) =>
        state is not { Running: true, Ending: false, Stage: { } stage } ? "HintDriftMeasureAgain"
        : state.Note == DriftNote.StarShowsTooLittle ? "HintDriftMeasureAgainFresh"
        : UnderTargetButNotDone(state, settings) || state.AsNearAsCanBeMeasured ? "HintDriftMeasureAgainCheck"
        : ForStage("HintDriftMeasureAgain", stage);

    /// <summary>The key for a stage's status.</summary>
    public static string StatusKey(DriftStatus status) => "DriftStatus" + status;

    /// <summary>The key for PHD2's link.</summary>
    public static string LinkKey(DriftPhdLink link) => "DriftPhd" + link;

    /// <summary>The key of what stands in the place of the figure when there is none.</summary>
    public static string NoFigureKey(DriftState state) =>
        state.Stage is null && !state.Running ? "DriftReadoutNone" : "DriftReadoutNoFigure";

    /// <summary>What the message bar is about.</summary>
    public static DriftBarKind BarKind(DriftState state) => state.Phase switch
    {
        _ when PuttingBack(state) => DriftBarKind.Working,
        _ when DoneOnAStarThatShowedTooLittle(state) => DriftBarKind.YourTurn,
        DriftPhase.Idle => BothDone(state) ? DriftBarKind.Done : DriftBarKind.YourTurn,
        DriftPhase.AwaitingConfirm or DriftPhase.Adjusting => DriftBarKind.YourTurn,
        DriftPhase.Paused => DriftBarKind.Paused,
        DriftPhase.Failed => DriftBarKind.Ended,
        DriftPhase.Done => DriftBarKind.Done,
        _ => DriftBarKind.Working
    };

    /// <summary>The bar's icon, by its name in <c>MenuIcon</c>: each kind's has a shape of its own.</summary>
    public static string BarIcon(DriftBarKind kind) => kind switch
    {
        DriftBarKind.Working => "hourglass",
        DriftBarKind.YourTurn => "arrow",
        DriftBarKind.Paused => "pause",
        DriftBarKind.Ended => "cross",
        _ => "tick"
    };

    /// <summary>
    /// The button to press next, which the card marks; null while there is none, and while the one it would be is
    /// greyed, as all are until PHD2 has been put back.
    /// </summary>
    public static DriftButton? NextButton(DriftState state, DriftSettings settings) => state.Phase switch
    {
        DriftPhase.AwaitingConfirm => Confirming(state) ? DriftButton.Slew : null,
        // As near as can be measured, Stop and Measure again are both right, so neither is marked. Under the target the
        // figure is to be measured again all the same: one with less noise can still end the stage as done.
        DriftPhase.Adjusting =>
            CanMeasureAgain(state) && (UnderTargetButNotDone(state, settings) || !state.AsNearAsCanBeMeasured)
                ? DriftButton.MeasureAgain
                : null,
        _ => CanStart(state) ? NextStart(state) : null
    };

    /// <summary>
    /// The Start button that comes next, whether or not it can be pressed yet; null when none is needed.
    /// </summary>
    public static DriftButton? NextStart(DriftState state)
    {
        if (state.Phase == DriftPhase.Failed || DoneOnAStarThatShowedTooLittle(state)) return StartOf(state.Stage);
        if (!state.Azimuth.Finished) return DriftButton.StartAzimuth;
        if (!state.Altitude.Finished) return DriftButton.StartAltitude;
        // Turning the altitude knob can move azimuth, so it is worth one more run, unless azimuth was the last one run.
        return state.Stage == DriftStage.Azimuth ? null : DriftButton.StartAzimuth;
    }

    /// <summary>A stage's own Start button.</summary>
    public static DriftButton StartOf(DriftStage? stage) =>
        stage == DriftStage.Altitude ? DriftButton.StartAltitude : DriftButton.StartAzimuth;

    /// <summary>Both stages are finished: each is done, or as near as can be measured.</summary>
    public static bool BothDone(DriftState state) => state.Azimuth.Finished && state.Altitude.Finished;

    /// <summary>The stage is done, but by a figure not to be relied on: it is worth running again.</summary>
    public static bool DoneOnAStarThatShowedTooLittle(DriftState state) =>
        state is { Phase: DriftPhase.Done, Note: DriftNote.StarShowsTooLittle };

    /// <summary>The key of a button's own words.</summary>
    public static string ButtonKey(DriftButton button) => button switch
    {
        DriftButton.StartAzimuth => "DriftStartAzimuth",
        DriftButton.StartAltitude => "DriftStartAltitude",
        DriftButton.Slew => "DriftConfirm",
        _ => "DriftMeasureAgain"
    };
}
