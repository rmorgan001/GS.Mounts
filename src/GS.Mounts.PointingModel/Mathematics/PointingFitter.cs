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

/// <summary>
/// Fits the six terms to a set of measurements (spec section 6). The reported fit always has six columns plus weak priors on CH and NP;
/// the ladder of term sets {IH, ID} → {IH, ID, MA, ME} → {IH, ID, CH, MA, ME} → all six, judged on the data rows alone, only decides what
/// may be called determined. Robust weights, the sessions and the status levels that need history are not decided here.
/// </summary>
public static class PointingFitter
{
    private const double Arc = PointingModelEquations.ArcsecPerRadian;
    private static readonly int[][] Ladder = [[0, 1], [0, 1, 4, 5], [0, 1, 2, 4, 5], [0, 1, 2, 3, 4, 5]];

    private const double HuberConstant = 1.5, TukeyConstant = 4.685, WeightSettled = 1e-4, ScaleFloor = 0.5, EarlyScaleArcsec = 30;
    private const int MaxIterations = 20, MinForScale = 8;

    /// <summary>Fits the measurements. Those with a weight of zero or less are ignored.</summary>
    public static PointingFitResult Fit(IReadOnlyList<PointingMeasurement> measurements, PointingFitSettings settings)
    {
        var data = measurements.Where(m => m.Weight > 0).ToArray();
        var weights = Enumerable.Repeat(1.0, data.Length).ToArray();
        if (settings.Robust == RobustMethod.None || data.Length < 2) return Weighted(data, settings) with { RobustWeights = weights };

        // Iteratively reweighted least squares (spec section 7.2): fit, weigh each by how far it falls, fit again until settled.
        var quick = settings with { LeaveOneOut = false };
        var settled = false;
        for (var iteration = 0; iteration < MaxIterations && !settled; iteration++)
        {
            var next = Weights(data, Weighted(Apply(data, weights), quick), settings);
            settled = next.Zip(weights, (a, b) => Math.Abs(a - b)).Max() <= WeightSettled;
            weights = next;
        }

        return Weighted(Apply(data, weights), settings) with { RobustWeights = weights, RobustUnsettled = !settled };
    }

    private static PointingMeasurement[] Apply(PointingMeasurement[] data, double[] weights) =>
        [.. data.Select((m, i) => m with { Weight = m.Weight * weights[i] })];

    // RA and declination are standardised separately, each by the measurement's uncertainty and then the axis's own robust scale; the
    // measurement takes the lower of its two weights.
    private static double[] Weights(PointingMeasurement[] data, PointingFitResult fit, PointingFitSettings settings)
    {
        var sigma = data.Select(m => Math.Sqrt(m.SigmaArcsec * m.SigmaArcsec + settings.SystematicFloorArcsec * settings.SystematicFloorArcsec)).ToArray();
        var ra = fit.ResidualRaArcsec.Select((r, i) => r / sigma[i]).ToArray();
        var dec = fit.ResidualDecArcsec.Select((r, i) => r / sigma[i]).ToArray();
        var early = data.Length < MinForScale;
        double sRa = early ? 0 : RobustScale(ra), sDec = early ? 0 : RobustScale(dec);
        return [.. data.Select((_, i) =>
        {
            var fixedScale = Math.Max(1, EarlyScaleArcsec / sigma[i]);
            return Math.Min(Weight(ra[i] / (early ? fixedScale : sRa), settings.Robust), Weight(dec[i] / (early ? fixedScale : sDec), settings.Robust));
        })];
    }

    private static double Weight(double u, RobustMethod method)
    {
        var size = Math.Abs(u);
        if (method == RobustMethod.Huber) return size <= HuberConstant ? 1 : HuberConstant / size;
        var t = size / TukeyConstant;
        // Never quite nothing: a measurement with no weight would drop out of the residuals.
        return t >= 1 ? 1e-6 : Math.Max((1 - t * t) * (1 - t * t), 1e-6);
    }

    // 1.4826 times the median absolute deviation, with a floor so that noise-free data do not collapse it to nothing.
    private static double RobustScale(double[] z)
    {
        static double Median(IEnumerable<double> values)
        {
            var sorted = values.Order().ToArray();
            var mid = sorted.Length / 2;
            return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
        }

        var median = Median(z);
        return Math.Max(1.4826 * Median(z.Select(v => Math.Abs(v - median))), ScaleFloor);
    }

    private static PointingFitResult Weighted(PointingMeasurement[] measurements, PointingFitSettings settings)
    {
        var data = measurements.Where(m => m.Weight > 0).ToArray();
        var n = data.Length;
        var terms = new double[6];
        var nan = Enumerable.Repeat(double.NaN, 6).ToArray();
        if (n == 0)
        {
            return new PointingFitResult
            {
                MeasurementCount = 0, Terms = terms, StandardErrors = nan, Covariance = null, Correlation = null, AdvisoryCorrelation = null,
                DataRank = 0, DegreesOfFreedom = 0, ResidualScale = 1, SupportedTerms = [], ConditionNumber = double.PositiveInfinity,
                Determined = new bool[6], Status = FitStatus.Collecting, RmsArcsec = 0, RmsRaArcsec = 0, RmsDecArcsec = 0, WeightedRmsArcsec = 0,
                ResidualRaArcsec = [], ResidualDecArcsec = [], HourAngleSpan = 0,
            };
        }

        var core = Solve(data, settings);
        var (a0, b0) = Design(data);

        // The data rows alone: which term sets the data can support, and the correlations among them.
        var weighted = ScaleRows(a0, core.RowScale);
        var supported = Array.Empty<int>();
        var condition = double.PositiveInfinity;
        double[,]? setCovariance = null;
        foreach (var set in Ladder)
        {
            var analysis = LeastSquaresSolver.Analyse(Columns(weighted, set));
            if (analysis.Covariance is null || analysis.Rank < set.Length || analysis.Condition >= settings.MaxConditionNumber) continue;

            supported = set;
            condition = analysis.Condition;
            setCovariance = analysis.Covariance;
        }

        var six = LeastSquaresSolver.Analyse(weighted);
        var advisory = six.Covariance is null ? null : Correlation(six.Covariance, 6);
        var setCorrelation = setCovariance is null ? null : Correlation(setCovariance, supported.Length);

        var se = nan;
        double[,]? covArc = null;
        double[,]? correlation = null;
        if (core.CovarianceRad is not null && core.DegreesOfFreedom >= settings.MinDegreesOfFreedom)
        {
            covArc = new double[6, 6];
            for (var i = 0; i < 6; i++)
                for (var j = 0; j < 6; j++) covArc[i, j] = core.CovarianceRad[i, j] * Arc * Arc;

            se = Enumerable.Range(0, 6).Select(i => Math.Sqrt(Math.Max(covArc[i, i], 0))).ToArray();
            correlation = Correlation(covArc, 6);
        }

        for (var i = 0; i < 6; i++) terms[i] = core.X[i] * Arc;

        var span = HourAngleSpan(data);
        var determined = new bool[6];
        if (covArc is not null)
        {
            var stable = settings.LeaveOneOut ? LeaveOneOutStable(data, settings, core.X, se) : Enumerable.Repeat(true, 6).ToArray();
            for (var t = 0; t < 6; t++)
            {
                var pos = Array.IndexOf(supported, t);
                if (pos < 0 || !(se[t] < settings.DeterminedSigmaArcsec) || !stable[t]) continue;
                if (t >= 2 && !CorrelationsOk(supported, pos, setCorrelation, settings.MaxCorrelation)) continue;
                if (t >= 4 && span < settings.MinPolarHourAngleSpan) continue;

                determined[t] = true;
            }
        }

        var dataOnly = DataOnly(Columns(weighted, supported), Scaled(b0, core.RowScale), supported, determined, core.DegreesOfFreedom, settings);

        var fitted = supported.Contains(4) && supported.Contains(5) && n >= settings.MinMeasurements && core.DegreesOfFreedom >= settings.MinDegreesOfFreedom;

        // Residuals of the reported fit, on the sky, in arcseconds.
        var resRa = new double[n];
        var resDec = new double[n];
        double sumRa = 0, sumDec = 0, sumW = 0, sumWeighted = 0;
        for (var i = 0; i < n; i++)
        {
            var (ex, ey) = PointingModelEquations.OnSky(core.X, data[i].HourAngle, data[i].Declination);
            resRa[i] = (b0[2 * i] - ex) * Arc;
            resDec[i] = (b0[2 * i + 1] - ey) * Arc;
            sumRa += resRa[i] * resRa[i];
            sumDec += resDec[i] * resDec[i];
            sumW += data[i].Weight;
            sumWeighted += data[i].Weight * (resRa[i] * resRa[i] + resDec[i] * resDec[i]);
        }

        return new PointingFitResult
        {
            MeasurementCount = n,
            Terms = terms,
            StandardErrors = se,
            Covariance = covArc,
            Correlation = correlation,
            AdvisoryCorrelation = advisory,
            DataRank = core.DataRank,
            DegreesOfFreedom = core.DegreesOfFreedom,
            ResidualScale = core.Scale,
            SupportedTerms = supported.Select(i => (PointingTerm)i).ToArray(),
            ConditionNumber = condition,
            Determined = determined,
            DataChNp = dataOnly.ChNp,
            Data = dataOnly.All,
            Status = fitted ? FitStatus.Fitted : FitStatus.Collecting,
            RmsArcsec = Math.Sqrt((sumRa + sumDec) / (2 * n)),
            RmsRaArcsec = Math.Sqrt(sumRa / n),
            RmsDecArcsec = Math.Sqrt(sumDec / n),
            WeightedRmsArcsec = Math.Sqrt(sumWeighted / (2 * sumW)),
            ResidualRaArcsec = resRa,
            ResidualDecArcsec = resDec,
            HourAngleSpan = span,
        };
    }

    private sealed record Core(double[] X, double[,]? CovarianceRad, double Scale, int DegreesOfFreedom, int DataRank, double[] RowScale);

    // The two-pass fit of spec sections 6.1 and 6.2: six columns plus the priors; s from the data rows; the data rescaled by s with the floor
    // added after; solved again with the priors in absolute units.
    private static Core Solve(PointingMeasurement[] data, PointingFitSettings settings)
    {
        var n = data.Length;
        var (a0, b0) = Design(data);
        var floor = settings.SystematicFloorArcsec / Arc;

        double[] RowScale(double s)
        {
            var k = new double[2 * n];
            for (var i = 0; i < n; i++)
            {
                var sigma = data[i].SigmaArcsec / Arc;
                var effective = Math.Max(Math.Sqrt(s * s * sigma * sigma + floor * floor), 0.01 / Arc);
                k[2 * i] = k[2 * i + 1] = Math.Sqrt(data[i].Weight) / effective;
            }

            return k;
        }

        double[] First() => RowScale(1);

        // Pass 1 uses the stated uncertainties, no floor, to find s.
        var plain = new double[2 * n];
        for (var i = 0; i < n; i++) plain[2 * i] = plain[2 * i + 1] = Math.Sqrt(data[i].Weight) / (data[i].SigmaArcsec / Arc);
        var pass1 = WithPriors(ScaleRows(a0, plain), Scaled(b0, plain), settings);
        var x1 = LeastSquaresSolver.Solve(pass1.A, pass1.B).X;
        var dataRank = LeastSquaresSolver.Analyse(ScaleRows(a0, plain)).Rank;
        var dof = 2 * n - dataRank;

        double s = 1;
        if (dof > 0)
        {
            double rss = 0;
            for (var r = 0; r < 2 * n; r++)
            {
                var model = 0.0;
                for (var j = 0; j < 6; j++) model += a0[r, j] * x1[j];
                var z = (b0[r] - model) * plain[r];
                rss += z * z;
            }

            s = Math.Sqrt(rss / dof);
        }

        var k2 = dof > 0 ? RowScale(s) : First();
        var pass2 = WithPriors(ScaleRows(a0, k2), Scaled(b0, k2), settings);
        var solution = LeastSquaresSolver.Solve(pass2.A, pass2.B);
        return new Core(solution.X, solution.Covariance, s, dof, dataRank, k2);
    }

    // The determined terms from a solve of the supported set with no prior rows, for sessions (spec 6.5) and carry-forward (11.2).
    private static (DataTerms All, ChNpEstimate ChNp) DataOnly(
        double[,] a, double[] b, int[] set, bool[] determined, int degreesOfFreedom, PointingFitSettings settings)
    {
        var found = Enumerable.Range(0, set.Length).Where(i => determined[set[i]]).ToArray();
        if (found.Length == 0) return (DataTerms.None, ChNpEstimate.None);
        var solution = LeastSquaresSolver.Solve(a, b);
        if (solution.Covariance is not { } c) return (DataTerms.None, ChNpEstimate.None);
        var covariance = new double[found.Length, found.Length];
        for (var i = 0; i < found.Length; i++)
            for (var j = 0; j < found.Length; j++) covariance[i, j] = c[found[i], found[j]] * Arc * Arc;
        var all = new DataTerms([.. found.Select(i => set[i])], [.. found.Select(i => solution.X[i] * Arc)], covariance, degreesOfFreedom);
        int ch = Array.IndexOf(set, 2), np = Array.IndexOf(set, 3);

        // A term the data give only loosely by themselves is not passed on, however tight the prior made it look.
        bool Passed(int term, int at) => at >= 0 && determined[term] && Math.Sqrt(c[at, at]) * Arc < settings.DeterminedSigmaArcsec;
        var (hasCh, hasNp) = (Passed(2, ch), Passed(3, np));
        return (all, !hasCh && !hasNp ? ChNpEstimate.None : new ChNpEstimate(
            hasCh ? solution.X[ch] * Arc : null, hasNp ? solution.X[np] * Arc : null,
            hasCh ? c[ch, ch] * Arc * Arc : 0, hasNp ? c[np, np] * Arc * Arc : 0,
            hasCh && hasNp ? c[ch, np] * Arc * Arc : 0, degreesOfFreedom));
    }

    private static (double[,] A, double[] B) WithPriors(double[,] a, double[] b, PointingFitSettings settings)
    {
        var m = a.GetLength(0);
        var all = new double[m + 2, 6];
        var rhs = new double[m + 2];
        for (var i = 0; i < m; i++)
        {
            for (var j = 0; j < 6; j++) all[i, j] = a[i, j];
            rhs[i] = b[i];
        }

        AddPriors(all, rhs, m, settings);
        return (all, rhs);
    }

    // The two priors as rows whose errors are independent and of unit size: the inverse of the lower-triangular root of their covariance.
    private static void AddPriors(double[,] a, double[] b, int row, PointingFitSettings settings)
    {
        double s1 = settings.PriorCh.SigmaArcsec / Arc, s2 = settings.PriorNp.SigmaArcsec / Arc;
        double v1 = settings.PriorCh.ValueArcsec / Arc, v2 = settings.PriorNp.ValueArcsec / Arc;
        var r = Math.Clamp(settings.PriorChNpCorrelation, -0.999, 0.999);
        var root = Math.Sqrt(1 - r * r);
        a[row, 2] = 1 / s1;
        b[row] = v1 / s1;
        a[row + 1, 2] = -r / (s1 * root);
        a[row + 1, 3] = 1 / (s2 * root);
        b[row + 1] = a[row + 1, 2] * v1 + a[row + 1, 3] * v2;
    }

    private static (double[,] A, double[] B) Design(PointingMeasurement[] data)
    {
        var a = new double[2 * data.Length, 6];
        var b = new double[2 * data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var (ex, ey) = PointingModelEquations.Rows(data[i].HourAngle, data[i].Declination);
            for (var j = 0; j < 6; j++)
            {
                a[2 * i, j] = ex[j];
                a[2 * i + 1, j] = ey[j];
            }

            b[2 * i] = data[i].OnSkyRa;
            b[2 * i + 1] = data[i].DeltaDeclination;
        }

        return (a, b);
    }

    private static double[,] ScaleRows(double[,] a, double[] k)
    {
        var m = a.GetLength(0);
        var w = new double[m, 6];
        for (var i = 0; i < m; i++)
            for (var j = 0; j < 6; j++) w[i, j] = a[i, j] * k[i];

        return w;
    }

    private static double[] Scaled(double[] b, double[] k) => b.Select((v, i) => v * k[i]).ToArray();

    private static double[,] Columns(double[,] a, int[] set)
    {
        var m = a.GetLength(0);
        var c = new double[m, set.Length];
        for (var i = 0; i < m; i++)
            for (var j = 0; j < set.Length; j++) c[i, j] = a[i, set[j]];

        return c;
    }

    private static double[,] Correlation(double[,] cov, int size)
    {
        var r = new double[size, size];
        for (var i = 0; i < size; i++)
            for (var j = 0; j < size; j++) r[i, j] = cov[i, j] / Math.Sqrt(cov[i, i] * cov[j, j]);

        return r;
    }

    // Among CH, NP, MA and ME (positions of the terms numbered 2 and above), every absolute correlation with another of them stays under the limit.
    private static bool CorrelationsOk(int[] set, int pos, double[,]? correlation, double limit)
    {
        if (correlation is null) return false;
        for (var other = 0; other < set.Length; other++)
            if (other != pos && set[other] >= 2 && Math.Abs(correlation[pos, other]) >= limit) return false;

        return true;
    }

    private static bool[] LeaveOneOutStable(PointingMeasurement[] data, PointingFitSettings settings, double[] full, double[] se)
    {
        var stable = Enumerable.Repeat(true, 6).ToArray();
        if (data.Length < 3) return stable;

        for (var left = 0; left < data.Length; left++)
        {
            var rest = data.Where((_, i) => i != left).ToArray();
            var x = Solve(rest, settings).X;
            for (var t = 0; t < 6; t++)
                if (Math.Abs(x[t] - full[t]) * Arc > settings.LeaveOneOutSigmas * se[t]) stable[t] = false;
        }

        return stable;
    }

    // The shortest arc holding every hour angle in the sky: the circle less its largest gap.
    private static double HourAngleSpan(PointingMeasurement[] data)
    {
        if (data.Length < 2) return 0;

        var a = data.Select(m => (m.SkyHourAngle % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI)).OrderBy(x => x).ToArray();
        var gap = a[0] + 2 * Math.PI - a[^1];
        for (var i = 1; i < a.Length; i++) gap = Math.Max(gap, a[i] - a[i - 1]);

        return 2 * Math.PI - gap;
    }
}
