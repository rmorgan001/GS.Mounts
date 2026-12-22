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

/// <summary>One term's history as a line with its band, in plot units.</summary>
public sealed class TermHistoryView
{
    /// <summary>The plot's width and height in plot units.</summary>
    public const double Width = 120, Height = 40;

    /// <summary>The line's points, oldest first.</summary>
    public IReadOnlyList<(double X, double Y)> Line { get; private init; } = [];

    /// <summary>The band of ± one standard error: the upper edge oldest first, then the lower edge newest first.</summary>
    public IReadOnlyList<(double X, double Y)> Band { get; private init; } = [];

    /// <summary>The value at the bottom and at the top of the plot, arcseconds.</summary>
    public double LowArcsec { get; private init; }

    /// <summary>The value at the bottom and at the top of the plot, arcseconds.</summary>
    public double HighArcsec { get; private init; }

    /// <summary>The number of syncs at the left and at the right.</summary>
    public int FromCount { get; private init; }

    /// <summary>The number of syncs at the left and at the right.</summary>
    public int ToCount { get; private init; }

    /// <summary>The newest value, arcseconds.</summary>
    public double Last { get; private init; }

    /// <summary>Lays out one term.</summary>
    /// <param name="steps">The history, oldest first.</param>
    /// <param name="term">Which term, 0 to 5.</param>
    public static TermHistoryView Of(IReadOnlyList<TermStepState> steps, int term)
    {
        if (steps.Count == 0) return new TermHistoryView();
        double Error(TermStepState s) => s.Errors[term] is { } e && double.IsFinite(e) ? e : 0;
        var low = steps.Min(s => s.Values[term] - Error(s));
        var high = steps.Max(s => s.Values[term] + Error(s));
        // A flat term is drawn in the middle of a band a few arcseconds wide, not as a line along the edge.
        if (high - low < 2) (low, high) = ((low + high) / 2 - 1, (low + high) / 2 + 1);
        var from = steps[0].Count;
        var to = steps[^1].Count;
        double X(int count) => to == from ? Width / 2 : (count - from) / (double)(to - from) * Width;
        double Y(double value) => (high - value) / (high - low) * Height;
        var upper = steps.Select(s => (X(s.Count), Y(s.Values[term] + Error(s)))).ToList();
        var lower = steps.Select(s => (X(s.Count), Y(s.Values[term] - Error(s)))).Reverse();
        return new TermHistoryView
        {
            Line = [.. steps.Select(s => (X(s.Count), Y(s.Values[term])))],
            Band = [.. upper, .. lower],
            LowArcsec = low, HighArcsec = high, FromCount = from, ToCount = to, Last = steps[^1].Values[term],
        };
    }
}

/// <summary>One term in a comparison of two frames.</summary>
/// <param name="Name">IH, ID, CH, NP, MA or ME.</param>
/// <param name="From">In the first frame.</param>
/// <param name="To">In the second.</param>
/// <param name="Difference">Second less first, arcseconds.</param>
/// <param name="Sigmas">The difference in combined standard errors, or null when either has no error.</param>
/// <param name="Changed">The difference is over the limit of combined standard errors.</param>
public sealed record TermComparison(string Name, PointingTermState From, PointingTermState To, double Difference, double? Sigmas, bool Changed);

/// <summary>Two frames side by side (spec section 11.4): each term with its error, how far apart they are in standard errors, and which changed.</summary>
public static class FrameCompareView
{
    /// <summary>A difference over this many combined standard errors is a change.</summary>
    public const double ChangeSigmas = 3;

    /// <summary>The terms the two frames both have, compared.</summary>
    public static IReadOnlyList<TermComparison> Terms(FrameState from, FrameState to) =>
        [.. from.Terms.Join(to.Terms, t => t.Name, t => t.Name, (a, b) =>
        {
            var difference = b.ValueArcsec - a.ValueArcsec;
            double? sigmas = a.ErrorArcsec is { } ea && b.ErrorArcsec is { } eb && ea * ea + eb * eb > 0
                ? Math.Abs(difference) / Math.Sqrt(ea * ea + eb * eb) : null;
            return new TermComparison(a.Name, a, b, difference, sigmas, sigmas > ChangeSigmas);
        })];
}
