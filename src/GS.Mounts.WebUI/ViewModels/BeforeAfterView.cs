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
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One bar of the before / after display.</summary>
/// <param name="Key">Which: PreFit, PostFit or Prediction.</param>
/// <param name="Arcsec">Its RMS.</param>
/// <param name="Fraction">How long its bar is, 0 to 1, against the longest.</param>
public sealed record RmsBar(string Key, double Arcsec, double Fraction);

/// <summary>
/// The before / after bar of the pointing model card (spec section 13, part 2): what single syncs leave, what the model leaves, and how
/// well the model predicts, each as a bar on one scale.
/// </summary>
public static class BeforeAfterView
{
    /// <summary>The bars that can be drawn, in order.</summary>
    /// <param name="preFit">What IH and ID alone leave, arcseconds.</param>
    /// <param name="postFit">What the fit leaves, arcseconds.</param>
    /// <param name="predictions">The syncs that had a prediction.</param>
    public static IReadOnlyList<RmsBar> Bars(double? preFit, double? postFit, IReadOnlyList<PredictionPointState> predictions)
    {
        var used = predictions.Where(p => p.Used).ToList();
        var figures = new List<(string Key, double Arcsec)>();
        if (preFit is { } before) figures.Add(("PreFit", before));
        if (postFit is { } after) figures.Add(("PostFit", after));
        if (used.Count > 0) figures.Add(("Prediction", PredictionChartView.Rms(used)));
        var longest = figures.Count == 0 ? 0 : figures.Max(f => f.Arcsec);
        return [.. figures.Select(f => new RmsBar(f.Key, f.Arcsec, longest > 0 ? f.Arcsec / longest : 0))];
    }
}
