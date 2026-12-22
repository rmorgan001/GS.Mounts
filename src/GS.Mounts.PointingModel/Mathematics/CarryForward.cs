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
/// Combines what earlier setups' own data said of CH and NP into the priors a new setup starts with (spec section 11.2). Setups that
/// agree are pooled by inverse variance; when they do not, the latest one is carried alone.
/// </summary>
public static class CarryForward
{
    private const double Confidence = 0.99;

    /// <summary>The priors to carry, or null when no setup determined either term.</summary>
    /// <param name="setups">The earlier setups' estimates, oldest first.</param>
    public static CarriedChNp? Combine(IReadOnlyList<ChNpEstimate> setups)
    {
        var used = setups.Where(s => s.Ch is not null || s.Np is not null).ToList();
        if (used.Count == 0) return null;

        var pooled = Pool(used);
        var values = used.Sum(s => (s.Ch is null ? 0 : 1) + (s.Np is null ? 0 : 1));
        var k = values - (pooled.Ch is null ? 0 : 1) - (pooled.Np is null ? 0 : 1);
        if (k > 0)
        {
            // One combined F test (spec section 6.5) of every setup against the pooled values.
            var t = used.Sum(s =>
            {
                var (a, b, c) = Information(s);
                var x = s.Ch is { } ch ? ch - pooled.Ch!.Value.ValueArcsec : 0;
                var y = s.Np is { } np ? np - pooled.Np!.Value.ValueArcsec : 0;
                return a * x * x + 2 * b * x * y + c * y * y;
            });
            var limit = FDistribution.Quantile(Confidence, k, Math.Max(1, used.Min(s => s.DegreesOfFreedom)));
            if (t / k > limit) return Pool([used[^1]]) with { Disagree = true };
        }

        return pooled;
    }

    // The inverse of a setup's covariance, over the terms it has: [a b; b c].
    private static (double A, double B, double C) Information(ChNpEstimate s)
    {
        if (s.Ch is null) return (0, 0, 1 / s.NpVariance);
        if (s.Np is null) return (1 / s.ChVariance, 0, 0);
        var det = s.ChVariance * s.NpVariance - s.Covariance * s.Covariance;
        return det > 0
            ? (s.NpVariance / det, -s.Covariance / det, s.ChVariance / det)
            : (1 / s.ChVariance, 0, 1 / s.NpVariance);
    }

    private static CarriedChNp Pool(IReadOnlyList<ChNpEstimate> setups)
    {
        double a = 0, b = 0, c = 0, u = 0, v = 0;
        foreach (var s in setups)
        {
            var (ia, ib, ic) = Information(s);
            var x = s.Ch ?? 0;
            var y = s.Np ?? 0;
            a += ia;
            b += ib;
            c += ic;
            u += ia * x + ib * y;
            v += ib * x + ic * y;
        }

        if (a == 0) return new CarriedChNp(null, new PointingPrior(v / c, Math.Sqrt(1 / c)), 0, setups.Count, false);
        if (c == 0) return new CarriedChNp(new PointingPrior(u / a, Math.Sqrt(1 / a)), null, 0, setups.Count, false);
        var det = a * c - b * b;
        var (vch, vnp, cov) = (c / det, a / det, -b / det);
        return new CarriedChNp(
            new PointingPrior(vch * u + cov * v, Math.Sqrt(vch)), new PointingPrior(cov * u + vnp * v, Math.Sqrt(vnp)),
            cov / Math.Sqrt(vch * vnp), setups.Count, false);
    }
}
