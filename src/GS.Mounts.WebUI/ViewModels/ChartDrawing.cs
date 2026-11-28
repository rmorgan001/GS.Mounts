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
using System.Text;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// A chart's lines as SVG paths, in a box <see cref="Width"/> by <see cref="Height"/> that is stretched to fit.
/// Strokes do not stretch with it, and a point is a stroke of no length, so it stays round.
/// </summary>
public static class ChartDrawing
{
    /// <summary>The box's width.</summary>
    public const int Width = 1000;

    /// <summary>The box's height.</summary>
    public const int Height = 400;

    // More than a screen shows apart.
    private const int Columns = 600;

    /// <summary>The joined path of a line or step series, or the bars of a column series; empty for a scatter.</summary>
    public static string Strokes(ChartLine line, ChartView view)
    {
        if (line.Choice.Style == SeriesStyle.Scatter) return "";
        var path = new StringBuilder();
        var zero = Y(0, view);
        double? lastY = null;
        foreach (var point in Thinned(line.Points, view))
        {
            var (x, y) = (X(point.Utc, view), Y(point.Value, view));
            switch (line.Choice.Style)
            {
                case SeriesStyle.Column:
                    path.Append(CultureInfo.InvariantCulture, $"M{x:0.#} {zero:0.#}V{y:0.#}");
                    break;
                case SeriesStyle.Step when lastY is not null:
                    path.Append(CultureInfo.InvariantCulture, $"H{x:0.#}V{y:0.#}");
                    break;
                default:
                    path.Append(CultureInfo.InvariantCulture, $"{(lastY is null ? 'M' : 'L')}{x:0.#} {y:0.#}");
                    break;
            }
            lastY = y;
        }
        return path.ToString();
    }

    /// <summary>The points' path, for a scatter or a series with a point size; otherwise empty.</summary>
    public static string Points(ChartLine line, ChartView view)
    {
        if (PointWidth(line.Choice) == 0) return "";
        var path = new StringBuilder();
        foreach (var point in Thinned(line.Points, view))
            path.Append(CultureInfo.InvariantCulture, $"M{X(point.Utc, view):0.#} {Y(point.Value, view):0.#}h0");
        return path.ToString();
    }

    /// <summary>The width of a series' points in screen pixels; 0 draws none.</summary>
    public static int PointWidth(ChartSeries series) =>
        series.PointSize > 0 ? series.PointSize : series.Style == SeriesStyle.Scatter ? 3 : 0;

    /// <summary>Where a value is drawn; outside the box if outside the range.</summary>
    public static double Y(double value, ChartView view) =>
        Height - (value - view.Bottom) / (view.Top - view.Bottom) * Height;

    private static double X(DateTime utc, ChartView view) =>
        (utc - view.From) / (view.To - view.From) * Width;

    // The lowest and highest of each column keep a spike that thinning would lose.
    private static IEnumerable<ChartPoint> Thinned(IReadOnlyList<ChartPoint> points, ChartView view)
    {
        if (points.Count <= Columns * 2) return points;
        return points.GroupBy(p => (int)(X(p.Utc, view) / Width * Columns)).SelectMany(column =>
        {
            var low = column.MinBy(p => p.Value);
            var high = column.MaxBy(p => p.Value);
            return low == high ? [low] : low.Utc < high.Utc ? new[] { low, high } : [high, low];
        });
    }
}
