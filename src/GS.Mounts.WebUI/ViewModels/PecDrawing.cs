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
using GS.Mounts.Core.Pec;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The PEC tab's pictures as SVG paths, in a box <see cref="Width"/> by <see cref="Height"/>.</summary>
public static class PecDrawing
{
    /// <summary>The box's width.</summary>
    public const int Width = 1000;

    /// <summary>The box's height.</summary>
    public const int Height = 300;

    /// <summary>Colours of the worm turns, one class each.</summary>
    public const int Turns = 5;

    /// <summary>A range of arcseconds for values, symmetrical about zero, rounded up, never less than ±2.</summary>
    public static double Range(IEnumerable<double> values)
    {
        var largest = values.Where(double.IsFinite).Select(Math.Abs).DefaultIfEmpty(0).Max();
        foreach (var step in new[] { 2.0, 5, 10, 15, 20, 30, 50, 75, 100, 150, 200 })
            if (largest * 1.1 <= step) return step;
        return Math.Ceiling(largest * 1.1 / 100) * 100;
    }

    /// <summary>The y of a value in a range ±<paramref name="range"/>.</summary>
    public static double Y(double value, double range) =>
        Math.Clamp(Height / 2.0 - value / range * (Height / 2.0 - 6), 0, Height);

    /// <summary>A joined line.</summary>
    public static string Line(IEnumerable<(double X, double Y)> points)
    {
        var path = new StringBuilder();
        var first = true;
        foreach (var (x, y) in points)
        {
            path.Append(CultureInfo.InvariantCulture, $"{(first ? 'M' : 'L')}{x:0.#} {y:0.#}");
            first = false;
        }
        return path.ToString();
    }

    /// <summary>Points, each a stroke of no length so that it stays round however the box is stretched.</summary>
    public static string Dots(IEnumerable<(double X, double Y)> points)
    {
        var path = new StringBuilder();
        foreach (var (x, y) in points) path.Append(CultureInfo.InvariantCulture, $"M{x:0.#} {y:0.#}h0");
        return path.ToString();
    }

    /// <summary>The fitted curve across one worm turn.</summary>
    public static string Curve(PecModel model, double range) =>
        Line(Enumerable.Range(0, 361).Select(i => (i / 360.0 * Width, Y(model.Error(i / 360.0), range))));

    /// <summary>What the capture has gathered so far, turn by turn: x is how far through the capture it was.</summary>
    /// <param name="samples">The samples.</param>
    /// <param name="startCycles">Worm turns at the start.</param>
    /// <param name="target">Worm turns asked for.</param>
    /// <param name="range">± arcseconds shown.</param>
    public static IReadOnlyList<string> CaptureByTurn(
        IReadOnlyList<PecSample> samples, double startCycles, int target, double range)
    {
        var turns = new List<(double, double)>[Math.Max(1, target)];
        for (var i = 0; i < turns.Length; i++) turns[i] = [];
        if (samples.Count == 0 || target < 1) return [.. turns.Select(_ => "")];
        // The error less where it started, so that each run begins on the axis.
        var first = samples[0].ErrorArcseconds;
        foreach (var s in samples)
        {
            var done = Math.Abs(s.Cycles - startCycles);
            var turn = Math.Clamp((int)Math.Floor(done), 0, turns.Length - 1);
            turns[turn].Add((done / target * Width, Y(s.ErrorArcseconds - first, range)));
        }
        return [.. turns.Select(t => Line(t))];
    }

    /// <summary>A capture's errors less where it started, for choosing the range.</summary>
    public static IEnumerable<double> Relative(IReadOnlyList<PecSample> samples) =>
        samples.Count == 0 ? [] : samples.Select(s => s.ErrorArcseconds - samples[0].ErrorArcseconds);

    /// <summary>A model's captured points across one worm turn, a path for each turn.</summary>
    public static IReadOnlyList<string> PointsByTurn(PecModel model, double range) =>
    [
        .. Enumerable.Range(0, Turns).Select(turn => Dots(model.Points
            .Where(p => p.Cycle % Turns == turn)
            .Select(p => (p.Phase * Width, Y(p.ErrorArcseconds - model.C0, range)))))
    ];

    /// <summary>The live trace across the time it covers, its mean taken out.</summary>
    public static string Trace(IReadOnlyList<PecSample> trace, double range, out double spanSeconds)
    {
        spanSeconds = 0;
        if (trace.Count < 2) return "";
        var (from, to) = (trace[0].Seconds, trace[^1].Seconds);
        spanSeconds = to - from;
        var mean = trace.Average(s => s.ErrorArcseconds);
        var span = Math.Max(1e-6, to - from);
        return Line(trace.Select(s => ((s.Seconds - from) / span * Width, Y(s.ErrorArcseconds - mean, range))));
    }

    /// <summary>The live trace's spread about its mean.</summary>
    public static IEnumerable<double> Centred(IReadOnlyList<PecSample> trace)
    {
        if (trace.Count == 0) return [];
        var mean = trace.Average(s => s.ErrorArcseconds);
        return trace.Select(s => s.ErrorArcseconds - mean);
    }

    /// <summary>Root mean square about the mean, arcseconds.</summary>
    public static double Rms(IReadOnlyList<PecSample> samples)
    {
        if (samples.Count == 0) return 0;
        var mean = samples.Average(s => s.ErrorArcseconds);
        // A steady drift, as from polar alignment, is not periodic error: the straight line through them is taken out.
        var middle = samples.Average(s => s.Seconds);
        var spread = samples.Sum(s => (s.Seconds - middle) * (s.Seconds - middle));
        var slope = spread > 0 ? samples.Sum(s => (s.Seconds - middle) * (s.ErrorArcseconds - mean)) / spread : 0;
        return Math.Sqrt(samples.Average(s => Math.Pow(s.ErrorArcseconds - mean - slope * (s.Seconds - middle), 2)));
    }

    /// <summary>The point at an angle on a dial of radius r about (c, c), 0 at the top, clockwise.</summary>
    public static (double X, double Y) OnDial(double phase, double c, double r)
    {
        var a = 2 * Math.PI * phase;
        return (c + r * Math.Sin(a), c - r * Math.Cos(a));
    }

    /// <summary>The arc of a dial from 0 round to a phase.</summary>
    public static string Arc(double phase, double c, double r)
    {
        phase = Math.Clamp(phase, 0, 0.9999);
        var (x, y) = OnDial(phase, c, r);
        var large = phase > 0.5 ? 1 : 0;
        return string.Create(CultureInfo.InvariantCulture,
            $"M{c:0.##} {c - r:0.##}A{r:0.##} {r:0.##} 0 {large} 1 {x:0.##} {y:0.##}");
    }

    /// <summary>A number for an SVG attribute.</summary>
    public static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
