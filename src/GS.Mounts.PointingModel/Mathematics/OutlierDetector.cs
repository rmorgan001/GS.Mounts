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
using GS.Mounts.PointingModel.Models;

namespace GS.Mounts.PointingModel.Mathematics;

/// <summary>The thresholds of outlier detection (spec section 7.3). Like every threshold they are settings.</summary>
public sealed class OutlierSettings
{
    /// <summary>The gross rule needs a fit made without the measurement, which needs at least this many measurements.</summary>
    public int MinForGross { get; init; } = 6;

    /// <summary>The outlier rule needs at least this many measurements.</summary>
    public int MinForOutlier { get; init; } = 8;

    /// <summary>A measurement is gross when its error is over the larger of this and <see cref="GrossScales"/> scale units, arcseconds (10′).</summary>
    public double GrossArcsec { get; init; } = 600;

    /// <summary>The number of robust scale units, each the measurement's uncertainty times the scale, beyond which an error is gross.</summary>
    public double GrossScales { get; init; } = 6;

    /// <summary>The leave-one-out standardised residual, in scale units, beyond which a measurement is an outlier.</summary>
    public double OutlierScales { get; init; } = 4;

    /// <summary>The floor of the robust scale, so that noise-free data do not collapse it to zero.</summary>
    public double ScaleFloor { get; init; } = 0.5;

    /// <summary>Until the outlier rule applies the scale is fixed at max(1, this ÷ σ), so a few bad early points cannot set it, arcseconds.</summary>
    public double EarlyScaleArcsec { get; init; } = 30;

    /// <summary>With too few measurements for the gross rule, only a raw error beyond this counts as gross, degrees.</summary>
    public double FallbackDegrees { get; init; } = 5;
}

/// <summary>What kind of suspect a measurement is.</summary>
public enum OutlierKind
{
    /// <summary>Not a suspect.</summary>
    None,

    /// <summary>Far off: over 10′, or six scale units.</summary>
    Gross,

    /// <summary>Does not fit its neighbours: its leave-one-out residual is over four scale units.</summary>
    Outlier,
}

/// <summary>The verdict on one measurement and the error it was judged by (on-sky RA and declination, arcseconds, data − model).</summary>
public sealed record OutlierFinding(OutlierKind Kind, double ErrorRaArcsec, double ErrorDecArcsec);

/// <summary>
/// Finds the measurements that do not belong (spec section 7.3). Each is judged by its leave-one-out error: its error against a
/// fit made without it. Judging all of them at once means that excluding one cannot flip others in and out. Flagged points are then
/// checked once more against a fit made without any flagged point, so that a good point that two bad ones had pulled aside is
/// let back in. The fits used here are reweighted as spec section 7.2 says, by <see cref="PointingFitter"/>.
/// </summary>
public static class OutlierDetector
{
    private const double Arc = PointingModelEquations.ArcsecPerRadian;

    /// <summary>Judges every measurement.</summary>
    /// <param name="data">The measurements the fit would use, in the order taken.</param>
    /// <param name="pinned">Measurements the person has chosen to keep, which are never flagged but still count in the fits.</param>
    /// <param name="fit">The fit settings (leave-one-out refits are switched off here).</param>
    /// <param name="settings">The thresholds.</param>
    /// <returns>One finding per measurement, in the same order.</returns>
    public static IReadOnlyList<OutlierFinding> Find(
        IReadOnlyList<PointingMeasurement> data, IReadOnlyList<bool> pinned, PointingFitSettings fit, OutlierSettings? settings = null)
    {
        settings ??= new OutlierSettings();
        var n = data.Count;
        if (n == 0) return [];
        fit = fit with { LeaveOneOut = false };
        var limit = settings.FallbackDegrees * 3600;

        if (n < settings.MinForGross)
        {
            // No fit to judge by: only a raw error that no real sync makes.
            return [.. data.Select((m, i) =>
            {
                var (ex, ey) = Measured(m);
                var gross = !pinned[i] && (Math.Abs(ex) > limit || Math.Abs(ey) > limit);
                return new OutlierFinding(gross ? OutlierKind.Gross : OutlierKind.None, ex, ey);
            })];
        }

        var errors = new (double Ex, double Ey)[n];
        for (var i = 0; i < n; i++)
            errors[i] = ErrorAgainst(data[i], PointingFitter.Fit([.. data.Where((_, j) => j != i)], fit));

        var sigma = data.Select(m => Math.Sqrt(m.SigmaArcsec * m.SigmaArcsec + fit.SystematicFloorArcsec * fit.SystematicFloorArcsec)).ToArray();
        var useScale = n >= settings.MinForOutlier;
        var scaleRa = useScale ? Scale(Enumerable.Range(0, n).Select(i => errors[i].Ex / sigma[i]), settings) : 0;
        var scaleDec = useScale ? Scale(Enumerable.Range(0, n).Select(i => errors[i].Ey / sigma[i]), settings) : 0;

        OutlierKind Judge(int i, (double Ex, double Ey) e)
        {
            if (pinned[i]) return OutlierKind.None;
            var early = Math.Max(1, settings.EarlyScaleArcsec / sigma[i]);
            var sRa = useScale ? scaleRa : early;
            var sDec = useScale ? scaleDec : early;
            if (Math.Abs(e.Ex) > Math.Max(settings.GrossArcsec, settings.GrossScales * sRa * sigma[i])
                || Math.Abs(e.Ey) > Math.Max(settings.GrossArcsec, settings.GrossScales * sDec * sigma[i]))
                return OutlierKind.Gross;
            return useScale && (Math.Abs(e.Ex / sigma[i]) / sRa > settings.OutlierScales || Math.Abs(e.Ey / sigma[i]) / sDec > settings.OutlierScales)
                ? OutlierKind.Outlier
                : OutlierKind.None;
        }

        var kinds = Enumerable.Range(0, n).Select(i => Judge(i, errors[i])).ToArray();
        var clean = Enumerable.Range(0, n).Where(i => kinds[i] == OutlierKind.None).ToList();
        if (clean.Count < n && clean.Count >= settings.MinForGross)
        {
            // The flagged ones against the model of the others alone: a good point that bad ones had pulled aside passes now.
            var cleanFit = PointingFitter.Fit([.. clean.Select(i => data[i])], fit);
            for (var i = 0; i < n; i++)
            {
                if (kinds[i] == OutlierKind.None) continue;
                errors[i] = ErrorAgainst(data[i], cleanFit);
                kinds[i] = Judge(i, errors[i]);
            }
        }

        return [.. Enumerable.Range(0, n).Select(i => new OutlierFinding(kinds[i], errors[i].Ex, errors[i].Ey))];
    }

    private static (double Ex, double Ey) Measured(PointingMeasurement m) =>
        (m.DeltaHourAngle * Math.Cos(m.Declination) * Arc, m.DeltaDeclination * Arc);

    private static (double Ex, double Ey) ErrorAgainst(PointingMeasurement m, PointingFitResult fit)
    {
        var (rx, ry) = PointingModelEquations.Rows(m.HourAngle, m.Declination);
        double px = 0, py = 0;
        for (var k = 0; k < PointingModelEquations.TermCount; k++)
        {
            px += rx[k] * fit.Terms[k];
            py += ry[k] * fit.Terms[k];
        }

        var (ex, ey) = Measured(m);
        return (ex - px, ey - py);
    }

    // The robust scale of standardised residuals: 1.4826 × the median absolute deviation, never under the floor.
    private static double Scale(IEnumerable<double> z, OutlierSettings settings)
    {
        var values = z.ToArray();
        var median = Median(values);
        return Math.Max(1.4826 * Median(values.Select(v => Math.Abs(v - median)).ToArray()), settings.ScaleFloor);
    }

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
