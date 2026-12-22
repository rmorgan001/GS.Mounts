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

/// <summary>What the leftover is plotted against.</summary>
public enum LeftoverAxis
{
    /// <summary>Hour angle, hours.</summary>
    HourAngle,
    /// <summary>Declination, degrees.</summary>
    Declination
}

/// <summary>The straight line through one direction's leftovers, and how well it fits them.</summary>
/// <param name="X1">Where it starts across.</param>
/// <param name="Y1">Where it starts down.</param>
/// <param name="X2">Where it ends across.</param>
/// <param name="Y2">Where it ends down.</param>
/// <param name="Correlation">Pearson's r between the leftover and what it is plotted against.</param>
public sealed record LeftoverTrend(double X1, double Y1, double X2, double Y2, double Correlation);

/// <summary>
/// The leftover plot of the pointing model card (spec section 13, part 6): what the fit leaves over at each sync in the fit, east-west
/// and north-south, against hour angle or declination. A flat band around zero is healthy; a slope or a curve is an error the six terms
/// do not model.
/// </summary>
public sealed class LeftoverPlotView
{
    /// <summary>The plot's width and height in plot units.</summary>
    public const double Width = 300, Height = 90;

    /// <summary>The least syncs a trend line is drawn for.</summary>
    public const int MinForTrend = 3;

    /// <summary>The leftovers towards the west, then towards the north.</summary>
    public IReadOnlyList<(double X, double Y)> West { get; private set; } = [];

    /// <summary>The leftovers towards the west, then towards the north.</summary>
    public IReadOnlyList<(double X, double Y)> North { get; private set; } = [];

    /// <summary>The trend of the west leftovers, or null with too few.</summary>
    public LeftoverTrend? WestTrend { get; private set; }

    /// <summary>The trend of the north leftovers, or null with too few.</summary>
    public LeftoverTrend? NorthTrend { get; private set; }

    /// <summary>The left and right edges, in hours or degrees.</summary>
    public double From { get; private init; }

    /// <summary>The left and right edges, in hours or degrees.</summary>
    public double To { get; private init; }

    /// <summary>The leftover at the top edge, arcseconds; the bottom edge is the same below zero.</summary>
    public double RangeArcsec { get; private init; }

    /// <summary>Whether anything is plotted.</summary>
    public bool Any => West.Count > 0;

    /// <summary>Plot units across for a value of the axis.</summary>
    public double XOf(double value) => (value - From) / (To - From) * Width;

    /// <summary>Plot units down for a leftover.</summary>
    public double YOf(double arcsec) => (1 - arcsec / RangeArcsec) / 2 * Height;

    /// <summary>The values of the axis to label.</summary>
    public IEnumerable<int> Ticks(LeftoverAxis axis)
    {
        var step = axis == LeftoverAxis.HourAngle ? 2 : 30;
        for (var v = (int)Math.Ceiling(From / step) * step; v <= To; v += step) yield return v;
    }

    /// <summary>Lays out one plot.</summary>
    /// <param name="points">The syncs of the frame; only those in the fit are plotted.</param>
    /// <param name="axis">What to plot against.</param>
    public static LeftoverPlotView Of(IReadOnlyList<SkyPointState> points, LeftoverAxis axis)
    {
        var used = points.Where(p => p.Kind is "Included" or "Kept" && p.ResidualRaArcsec is not null && p.ResidualDecArcsec is not null).ToList();
        double Value(SkyPointState p) => axis == LeftoverAxis.HourAngle ? p.HourAngleHours : p.DeclinationDegrees;
        var (floor, ceiling, margin) = axis == LeftoverAxis.HourAngle ? (-12.0, 12.0, 0.5) : (-90.0, 90.0, 5.0);
        var from = used.Count == 0 ? (axis == LeftoverAxis.HourAngle ? -6 : -30) : Math.Max(floor, used.Min(Value) - margin);
        var to = used.Count == 0 ? (axis == LeftoverAxis.HourAngle ? 6 : 60) : Math.Min(ceiling, used.Max(Value) + margin);
        if (to - from < 1e-6) (from, to) = (from - 1, to + 1);
        var largest = used.Count == 0 ? 0 : used.Max(p => Math.Max(Math.Abs(p.ResidualRaArcsec!.Value), Math.Abs(p.ResidualDecArcsec!.Value)));
        var view = new LeftoverPlotView { From = from, To = to, RangeArcsec = Math.Max(5, largest * 1.15) };
        view.West = [.. used.Select(p => (view.XOf(Value(p)), view.YOf(p.ResidualRaArcsec!.Value)))];
        view.North = [.. used.Select(p => (view.XOf(Value(p)), view.YOf(p.ResidualDecArcsec!.Value)))];
        view.WestTrend = view.Trend([.. used.Select(p => (Value(p), p.ResidualRaArcsec!.Value))]);
        view.NorthTrend = view.Trend([.. used.Select(p => (Value(p), p.ResidualDecArcsec!.Value))]);
        return view;
    }

    private LeftoverTrend? Trend(List<(double X, double Y)> data)
    {
        if (data.Count < MinForTrend) return null;
        var (mx, my) = (data.Average(d => d.X), data.Average(d => d.Y));
        double sxx = data.Sum(d => (d.X - mx) * (d.X - mx)), syy = data.Sum(d => (d.Y - my) * (d.Y - my)), sxy = data.Sum(d => (d.X - mx) * (d.Y - my));
        if (sxx <= 0) return null;
        var slope = sxy / sxx;
        // A line of no scatter is a perfectly flat one, which is no trend.
        var r = syy <= 0 ? 0 : sxy / Math.Sqrt(sxx * syy);
        double At(double x) => my + slope * (x - mx);
        var (xa, xb) = (data.Min(d => d.X), data.Max(d => d.X));
        return new LeftoverTrend(XOf(xa), YOf(At(xa)), XOf(xb), YOf(At(xb)), r);
    }
}
