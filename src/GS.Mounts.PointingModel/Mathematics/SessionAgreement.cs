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
/// Whether a permanent pier's terms agree across sessions (spec section 6.5): each session's data-only fit against the one before,
/// over the terms both determined, by one combined F test.
/// </summary>
public static class SessionAgreement
{
    /// <summary>Whether at least one pair of sessions could be compared and every pair that could be agrees.</summary>
    /// <param name="sessions">Each session's determined terms, oldest first.</param>
    /// <param name="confidence">The level of the test.</param>
    public static bool Agree(IReadOnlyList<DataTerms> sessions, double confidence = 0.99)
    {
        var told = sessions.Where(s => s.Terms.Length > 0).ToList();
        var compared = false;
        for (var i = 1; i < told.Count; i++)
        {
            var (before, after) = (told[i - 1], told[i]);
            var common = before.Terms.Intersect(after.Terms).ToArray();
            var k = common.Length;
            if (k == 0) continue;

            var difference = new double[k];
            var covariance = new double[k, k];
            for (var a = 0; a < k; a++)
            {
                int ba = Array.IndexOf(before.Terms, common[a]), aa = Array.IndexOf(after.Terms, common[a]);
                difference[a] = after.Values[aa] - before.Values[ba];
                for (var b = 0; b < k; b++)
                    covariance[a, b] = before.Covariance[ba, Array.IndexOf(before.Terms, common[b])]
                                       + after.Covariance[aa, Array.IndexOf(after.Terms, common[b])];
            }

            if (Statistic(covariance, difference) is not { } t) return false;
            var freedom = Math.Max(1, Math.Min(before.DegreesOfFreedom, after.DegreesOfFreedom));
            if (t / k > FDistribution.Quantile(confidence, k, freedom)) return false;
            compared = true;
        }

        return compared;
    }

    // d transposed times the inverse of C times d, by the Cholesky root of C; null when C is not positive definite.
    private static double? Statistic(double[,] c, double[] d)
    {
        var n = d.Length;
        var root = new double[n, n];
        var z = new double[n];
        double total = 0;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j <= i; j++)
            {
                var sum = c[i, j];
                for (var m = 0; m < j; m++) sum -= root[i, m] * root[j, m];
                if (i != j) root[i, j] = sum / root[j, j];
                else if (sum > 0) root[i, i] = Math.Sqrt(sum);
                else return null;
            }

            var rest = d[i];
            for (var m = 0; m < i; m++) rest -= root[i, m] * z[m];
            z[i] = rest / root[i, i];
            total += z[i] * z[i];
        }

        return total;
    }
}
