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
namespace GS.Mounts.PointingModel.Mathematics;

/// <summary>The thresholds of the unmodelled pattern flag (spec section 7.4). Like every threshold they are settings.</summary>
public sealed class PatternSettings
{
    /// <summary>The least syncs in the fit before a pattern is looked for.</summary>
    public int MinMeasurements { get; init; } = 10;

    /// <summary>The absolute correlation over which a leftover is said to trend with hour angle or declination.</summary>
    public double MinCorrelation { get; init; } = 0.6;

    /// <summary>
    /// How much the trend must change the leftover across the syncs, arcseconds: a correlation says nothing of a leftover that is only
    /// rounding, so a trend smaller than a couple of syncs' own uncertainty is not a pattern.
    /// </summary>
    public double MinAmplitudeArcsec { get; init; } = 20;

    /// <summary>The absolute correlation each half of the syncs, older and newer, must show on its own, in the same direction, for the trend to be stable over time.</summary>
    public double MinHalfCorrelation { get; init; } = 0.3;
}

/// <summary>What a leftover is trending with.</summary>
public enum PatternAgainst
{
    /// <summary>Hour angle.</summary>
    HourAngle,
    /// <summary>Declination.</summary>
    Declination
}

/// <summary>Which leftover is trending.</summary>
public enum PatternDirection
{
    /// <summary>The east-west leftover, eₓ.</summary>
    West,
    /// <summary>The north-south leftover, eᵧ.</summary>
    North
}

/// <summary>One sync in the fit with what the fit leaves over at it.</summary>
/// <param name="HourAngleHours">Where it was on the sky.</param>
/// <param name="DeclinationDegrees">Where it was on the sky.</param>
/// <param name="West">The east-west leftover, arcseconds.</param>
/// <param name="North">The north-south leftover, arcseconds.</param>
public sealed record PatternPoint(double HourAngleHours, double DeclinationDegrees, double West, double North);

/// <summary>A leftover that trends with where the telescope points.</summary>
/// <param name="Direction">Which leftover.</param>
/// <param name="Against">What it trends with.</param>
/// <param name="Correlation">Pearson's r over all the syncs, the strongest of those that pass.</param>
public sealed record PatternFinding(PatternDirection Direction, PatternAgainst Against, double Correlation);

/// <summary>
/// The unmodelled pattern flag (spec section 7.4, systematic model error): what the six terms leave over trends with hour angle or
/// declination, and the same way early and late. That is not an isolated bad sync, so nothing is excluded; it says the mount does
/// something the model has no term for, such as flexure.
/// </summary>
public static class UnmodelledPattern
{
    /// <summary>The strongest trend, or null when there is none.</summary>
    /// <param name="inOrder">The syncs in the fit, in the order taken, with what the fit leaves at each.</param>
    /// <param name="settings">The thresholds.</param>
    public static PatternFinding? Find(IReadOnlyList<PatternPoint> inOrder, PatternSettings? settings = null)
    {
        settings ??= new PatternSettings();
        if (inOrder.Count < Math.Max(settings.MinMeasurements, 4)) return null;
        var half = inOrder.Count / 2;
        PatternFinding? best = null;
        foreach (var direction in Enum.GetValues<PatternDirection>())
        {
            foreach (var against in Enum.GetValues<PatternAgainst>())
            {
                double X(PatternPoint p) => against == PatternAgainst.HourAngle ? p.HourAngleHours : p.DeclinationDegrees;
                double Y(PatternPoint p) => direction == PatternDirection.West ? p.West : p.North;
                var all = Correlation(inOrder, X, Y);
                if (!(Math.Abs(all) > settings.MinCorrelation)) continue;
                if (Amplitude(inOrder, X, Y, all) < settings.MinAmplitudeArcsec) continue;
                var (early, late) = (Correlation([.. inOrder.Take(half)], X, Y), Correlation([.. inOrder.Skip(half)], X, Y));
                if (Math.Sign(early) != Math.Sign(all) || Math.Sign(late) != Math.Sign(all)) continue;
                if (Math.Abs(early) < settings.MinHalfCorrelation || Math.Abs(late) < settings.MinHalfCorrelation) continue;
                if (best is null || Math.Abs(all) > Math.Abs(best.Correlation)) best = new PatternFinding(direction, against, all);
            }
        }

        return best;
    }

    // How much the least-squares line changes the leftover from one end of the data to the other.
    private static double Amplitude(IReadOnlyList<PatternPoint> data, Func<PatternPoint, double> x, Func<PatternPoint, double> y, double r)
    {
        var (mx, my) = (data.Average(x), data.Average(y));
        double sxx = data.Sum(p => Math.Pow(x(p) - mx, 2)), syy = data.Sum(p => Math.Pow(y(p) - my, 2));
        var slope = r * Math.Sqrt(syy / sxx);
        return Math.Abs(slope) * (data.Max(x) - data.Min(x));
    }

    // Pearson's r, 0 when either has no spread.
    private static double Correlation(IReadOnlyList<PatternPoint> data, Func<PatternPoint, double> x, Func<PatternPoint, double> y)
    {
        var (mx, my) = (data.Average(x), data.Average(y));
        double sxx = data.Sum(p => Math.Pow(x(p) - mx, 2)), syy = data.Sum(p => Math.Pow(y(p) - my, 2)), sxy = data.Sum(p => (x(p) - mx) * (y(p) - my));
        return sxx <= 0 || syy <= 0 ? 0 : sxy / Math.Sqrt(sxx * syy);
    }
}
