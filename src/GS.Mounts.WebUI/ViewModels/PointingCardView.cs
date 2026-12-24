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
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One thing still to do: the words for it, the words of its help, and what goes into the first.</summary>
public sealed record PointingTodo(string Key, string HelpKey, params object[] Args);

/// <summary>What the pointing model card says, worked out from its state (docs/specs/pointing-model.md, section 12.1).</summary>
public static class PointingCardView
{
    private const int Ma = 4;
    private const int Me = 5;

    /// <summary>An error in arcseconds, in arcminutes from 60 arcseconds up (spec section 2).</summary>
    public static string Angle(double arcseconds)
    {
        var size = Math.Abs(arcseconds);
        return size >= 60
            ? (size / 60).ToString("0.0", CultureInfo.CurrentCulture) + "\u2032"
            : size.ToString("0", CultureInfo.CurrentCulture) + "\u2033";
    }

    /// <summary>A signed value.</summary>
    public static string Signed(double arcseconds) =>
        (arcseconds < 0 ? "\u2212" : arcseconds > 0 ? "+" : "") + Angle(arcseconds);

    /// <summary>The key of the word for how sure the card is of a term: determined, an estimate or not fitted.</summary>
    public static string TermKey(PointingTermState term) =>
        term.ErrorArcsec is null ? "PmTermNotFitted" : term.Determined ? "PmTermDetermined" : "PmTermEstimate";

    /// <summary>The same, saying when a term this setup has not determined rests on what earlier setups found.</summary>
    public static string TermKey(PointingTermState term, PointingModelState state) =>
        !term.Determined && state.CarriedTerms.Contains(term.Name) ? "PmTermCarried" : TermKey(term);

    /// <summary>The key of the full name of a term.</summary>
    public static string TermNameKey(string name) => "PmTerm" + name;

    /// <summary>The key of the status badge.</summary>
    public static string StatusKey(PointingModelState state) =>
        state.Suspect ? "PmStatusSuspect"
        : state.MeasurementTrusted ? "PmStatusMeasurementTrusted"
        : state.PolarTrusted ? "PmStatusPolarTrusted" : state.Fitted ? "PmStatusFitted" : "PmStatusCollecting";

    /// <summary>The style name of the status badge, which the card and the phone share.</summary>
    public static string StatusClass(PointingModelState state) =>
        state.Suspect ? "suspect" : state.MeasurementTrusted ? "measurementtrusted" : state.PolarTrusted ? "polartrusted" : state.Fitted ? "fitted" : "collecting";

    /// <summary>The words, as a key and its arguments, that say why the status is what it is: what to read beside the badge.</summary>
    public static (string Key, object[] Args) ReasonKey(PointingModelState state) =>
        state.Suspect ? (SuspectKey(state.SuspectReason), [])
        : state.MeasurementTrusted ? ("PmMeasurementSuitable", [])
        : state.PolarTrusted ? ("PmPolarSuitable", [])
        : state.Fitted ? ("PmPolarNone", [])
        : ("PmNeedsSyncs", [SyncsNeeded(state)]);

    /// <summary>The key of what one missing Polar Trusted condition needs.</summary>
    public static string MissingKey(string condition) => "PmNeeds" + condition;

    /// <summary>The key of what one missing Measurement Trusted condition needs.</summary>
    public static string MeasurementMissingKey(string condition) => "PmMtNeeds" + condition;

    /// <summary>
    /// What is still to be done, in order: the coordinates to send, then the syncs for a first fit, or what the next trust still needs.
    /// </summary>
    public static IReadOnlyList<PointingTodo> Todo(PointingModelState state)
    {
        var todo = new List<PointingTodo>();
        var wrong = WrongCoordinates(state);
        var noFigure = Polar(state) is null && !wrong;
        if (!state.PolarTrusted && state.Coordinates.Length > 0 && !wrong)
            todo.Add(new("PmCoordinates" + state.Coordinates, "PmHelpNeedsCoordinates"));
        if (state.Copying is { } copying)
        {
            todo.Add(copying.Disagrees
                ? new("PmNeedsCopyAgree", "PmHelpCopyForward")
                : new("PmNeedsCopySyncs", "PmHelpCopyForward", Math.Max(0, copying.Needed - copying.Have)));
            return todo;
        }
        if (noFigure && !state.Fitted) todo.Add(new("PmNeedsSyncs", "PmHelpNeedsSyncs", SyncsNeeded(state)));
        else if (ShowsMissing(state)) todo.AddRange(state.PolarMissing.Select(c => new PointingTodo(MissingKey(c), "PmHelpNeeds" + c)));
        else if (noFigure && !state.PolarTrusted) todo.Add(new("PmNeedsSpread", "PmHelpNeedsSpan"));
        if (ShowsMeasurementMissing(state))
            todo.AddRange(state.MeasurementMissing.Select(c => new PointingTodo(MeasurementMissingKey(c), "PmHelpNeeds" + c)));
        return todo;
    }

    /// <summary>The key of the reason a measurement is set aside.</summary>
    public static string OutlierKey(string reason) => "PmOutlier" + reason;

    /// <summary>The key of the reason the model is Suspect.</summary>
    public static string SuspectKey(string reason) => "PmSuspect" + reason;

    /// <summary>The key of what the integrity means.</summary>
    public static string IntegrityKey(PointingIntegrity integrity) => integrity switch
    {
        PointingIntegrity.Valid => "PmIntegrityValid",
        PointingIntegrity.Uncertain => "PmIntegrityUncertain",
        _ => "PmIntegrityInvalid"
    };

    /// <summary>Whether the polar error is determined: both MA and ME are (spec section 12.1). Nothing precise is said otherwise.</summary>
    public static bool PolarDetermined(PointingModelState state) =>
        state.Terms.Count > Me && state.Terms[Ma].Determined && state.Terms[Me].Determined
        && state.Terms[Ma].ErrorArcsec is not null && state.Terms[Me].ErrorArcsec is not null;

    /// <summary>The syncs look like the other kind of coordinates, so that the polar figures are mostly precession.</summary>
    public static bool WrongCoordinates(PointingModelState state) => state.Suspect && state.SuspectReason == "Coordinates";

    /// <summary>
    /// The polar headline's parts: how far east (negative: west) and how high (negative: low) the mount's pole is, and the uncertainty, all
    /// arcseconds. The uncertainty is twice the standard error, with the errors that more syncs do not average out allowed for in full.
    /// Null while the model is Suspect or its reference is in doubt, when nothing is reported as a measurement (spec section 7.4).
    /// </summary>
    public static (double East, double High, double Error)? Polar(PointingModelState state) =>
        PolarDetermined(state) && !Doubted(state)
            ? (state.Terms[Ma].ValueArcsec, state.Terms[Me].ValueArcsec,
                2 * double.Hypot(Math.Max(state.Terms[Ma].ErrorArcsec!.Value, state.Terms[Me].ErrorArcsec!.Value), state.SystematicFloorArcsec))
            : null;

    private static bool Doubted(PointingModelState state) => state.Suspect || state.Integrity != PointingIntegrity.Valid;

    /// <summary>One word for how the model in use stands, for its heading, and whether it wants looking at.</summary>
    public static (string Key, bool Attention) ModelStanding(PointingModelState state)
    {
        if (Doubted(state)) return ("PmModelCheck", true);
        return state.Score switch
        {
            null or { Reason: "TooFewSyncs" or "Unchecked" } => ("PmSeriesCollecting", false),
            { Score: 0 } => ("PmSeriesDoNotUse", true),
            _ => ("PmSeriesReady", false),
        };
    }

    /// <summary>There are polar figures and they are being held back; wrong coordinates have words of their own.</summary>
    public static bool PolarWithheld(PointingModelState state) => PolarDetermined(state) && Doubted(state) && !WrongCoordinates(state);

    /// <summary>
    /// Which way to turn the polar axis to correct it, as the keys of the words: against the error, and only where the error is more than its
    /// uncertainty. Null when nothing should be acted on. The figures are of the raised pole, so the directions are the same in either
    /// hemisphere.
    /// </summary>
    public static (string? Azimuth, string? Altitude)? Turn(PointingModelState state) =>
        Polar(state) is { } p
            ? (Math.Abs(p.East) > p.Error ? p.East > 0 ? "PmTurnWest" : "PmTurnEast" : null,
                Math.Abs(p.High) > p.Error ? p.High > 0 ? "PmTurnDown" : "PmTurnUp" : null)
            : null;

    /// <summary>Whether the headline rests on the default assumption that cone and non-perpendicularity are small, because neither is determined.</summary>
    public static bool AssumesSmallCone(PointingModelState state) =>
        state.Terms.Count > 3 && !state.Terms[2].Determined && !state.Terms[3].Determined && !state.CarriedTerms.Contains("CH");

    /// <summary>Syncs in fewer places than this take something off a score (spec section 12.6).</summary>
    public const int FullScorePlaces = 12;

    /// <summary>The models ready to be used, those that score 1 or more, best first.</summary>
    public static IReadOnlyList<PointingModelEntry> Ranked(PointingModelState state) =>
        [.. state.Models.Where(m => m.Score.Score > 0).OrderByDescending(m => m.Score.Score).ThenBy(m => m.Name, StringComparer.CurrentCulture)];

    /// <summary>Whether to say what Polar Trusted still needs: once there is a model, until it is reached.</summary>
    public static bool ShowsMissing(PointingModelState state) => state.Fitted && !state.PolarTrusted && state.PolarMissing.Count > 0;

    /// <summary>Whether to say what Measurement Trusted still needs: once the polar terms are trusted, until it is reached.</summary>
    public static bool ShowsMeasurementMissing(PointingModelState state) =>
        state.PolarTrusted && !state.MeasurementTrusted && state.MeasurementMissing.Count > 0;

    /// <summary>The words of the cross-check against drift alignment (spec section 13, part 4), or null when there is no drift run.</summary>
    public static string? CrossCheckKey(PointingModelState state) =>
        state.DriftAgrees is { } agrees ? agrees ? "PmCrossCheckAgrees" : "PmCrossCheckDisagrees" : null;

    /// <summary>Syncs the fit still wants before there is a model at all (spec section 6.2).</summary>
    public static int SyncsNeeded(PointingModelState state) => Math.Max(0, 5 - state.Included);
}
