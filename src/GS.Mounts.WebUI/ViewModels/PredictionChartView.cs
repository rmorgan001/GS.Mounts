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

/// <summary>One bar of the prediction chart.</summary>
/// <param name="Id">The measurement.</param>
/// <param name="X">Across the plot, the middle of its slot.</param>
/// <param name="Height">Its height, from the bottom of the plot.</param>
/// <param name="Used">The sync is in the fit.</param>
/// <param name="OverLimit">The miss is over the limit the status asks for.</param>
public sealed record PredictionBar(Guid Id, double X, double Height, bool Used, bool OverLimit);

/// <summary>
/// The prediction check of the pointing model card (spec section 13, part 1): how far each new sync fell from where the model
/// predicted, as a running chart of the latest syncs, with the limit the status asks for.
/// </summary>
public sealed class PredictionChartView
{
    /// <summary>The most syncs shown.</summary>
    public const int Capacity = 30;

    /// <summary>The plot's width and height in plot units.</summary>
    public const double Width = 300, Height = 70;

    /// <summary>The bars, oldest first.</summary>
    public IReadOnlyList<PredictionBar> Bars { get; private init; } = [];

    /// <summary>The miss at the top of the plot, arcseconds.</summary>
    public double TopArcsec { get; private init; }

    /// <summary>How high the limit is on the plot.</summary>
    public double LimitHeight { get; private init; }

    /// <summary>The newest sync with a prediction, if any.</summary>
    public PredictionPointState? Last { get; private init; }

    /// <summary>The RMS of the misses, arcseconds.</summary>
    /// <param name="points">The syncs, at least one.</param>
    public static double Rms(IReadOnlyList<PredictionPointState> points) => Math.Sqrt(points.Average(p => p.MissArcsec * p.MissArcsec));

    /// <summary>Lays out the chart.</summary>
    /// <param name="points">The syncs that had a prediction, oldest first.</param>
    /// <param name="limitArcsec">The limit the status asks of the prediction RMS.</param>
    public static PredictionChartView Of(IReadOnlyList<PredictionPointState> points, double limitArcsec)
    {
        var shown = points.Count > Capacity ? points.Skip(points.Count - Capacity).ToList() : [.. points];
        var top = Math.Max(limitArcsec * 1.5, shown.Count == 0 ? 0 : shown.Max(p => p.MissArcsec) * 1.1);
        var slot = Width / Capacity;
        return new PredictionChartView
        {
            TopArcsec = top,
            LimitHeight = limitArcsec / top * Height,
            Last = points.Count == 0 ? null : points[^1],
            Bars = [.. shown.Select((p, i) => new PredictionBar(p.Id, (i + 0.5) * slot, p.MissArcsec / top * Height, p.Used, p.MissArcsec > limitArcsec))],
        };
    }
}
