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

/// <summary>
/// A singular value decomposition A = U·Σ·Vᵀ by one-sided Jacobi (Hestenes) rotations: short, accurate in relative terms
/// and fast for six columns and a few hundred rows (spec section 6.1). Normal equations are never formed.
/// </summary>
public sealed class JacobiSvd
{
    private const double Epsilon = 2.220446049250313e-16;
    private const int MaxSweeps = 60;

    private JacobiSvd(double[,] u, double[] singular, double[,] v)
    {
        U = u;
        Singular = singular;
        V = v;
    }

    /// <summary>The left factor, rows × columns, with unit columns (a zero column where the singular value is zero).</summary>
    public double[,] U { get; }

    /// <summary>The singular values, largest first.</summary>
    public double[] Singular { get; }

    /// <summary>The right factor, columns × columns, orthogonal.</summary>
    public double[,] V { get; }

    /// <summary>Decomposes a matrix with at least as many rows as columns.</summary>
    public static JacobiSvd Decompose(double[,] a)
    {
        var m = a.GetLength(0);
        var n = a.GetLength(1);
        if (m < n) throw new ArgumentException("The matrix needs at least as many rows as columns.", nameof(a));

        var w = (double[,])a.Clone();
        var v = new double[n, n];
        for (var i = 0; i < n; i++) v[i, i] = 1;

        for (var sweep = 0; sweep < MaxSweeps; sweep++)
        {
            var rotated = false;
            for (var i = 0; i < n - 1; i++)
            {
                for (var j = i + 1; j < n; j++)
                {
                    double alpha = 0, beta = 0, gamma = 0;
                    for (var k = 0; k < m; k++)
                    {
                        alpha += w[k, i] * w[k, i];
                        beta += w[k, j] * w[k, j];
                        gamma += w[k, i] * w[k, j];
                    }

                    if (gamma == 0 || Math.Abs(gamma) <= Epsilon * Math.Sqrt(alpha * beta)) continue;

                    rotated = true;
                    var zeta = (beta - alpha) / (2 * gamma);
                    var t = Math.Sign(zeta == 0 ? 1 : zeta) / (Math.Abs(zeta) + Math.Sqrt(1 + zeta * zeta));
                    var c = 1 / Math.Sqrt(1 + t * t);
                    var s = c * t;
                    for (var k = 0; k < m; k++)
                    {
                        var wi = w[k, i];
                        var wj = w[k, j];
                        w[k, i] = c * wi - s * wj;
                        w[k, j] = s * wi + c * wj;
                    }

                    for (var k = 0; k < n; k++)
                    {
                        var vi = v[k, i];
                        var vj = v[k, j];
                        v[k, i] = c * vi - s * vj;
                        v[k, j] = s * vi + c * vj;
                    }
                }
            }

            if (!rotated) break;
        }

        var norms = new double[n];
        for (var j = 0; j < n; j++)
        {
            double sum = 0;
            for (var k = 0; k < m; k++) sum += w[k, j] * w[k, j];
            norms[j] = Math.Sqrt(sum);
        }

        var order = Enumerable.Range(0, n).OrderByDescending(j => norms[j]).ToArray();
        var u = new double[m, n];
        var sorted = new double[n];
        var vs = new double[n, n];
        for (var c = 0; c < n; c++)
        {
            var j = order[c];
            sorted[c] = norms[j];
            for (var k = 0; k < m; k++) u[k, c] = norms[j] > 0 ? w[k, j] / norms[j] : 0;
            for (var k = 0; k < n; k++) vs[k, c] = v[k, j];
        }

        return new JacobiSvd(u, sorted, vs);
    }

    /// <summary>
    /// The numerical rank: singular values below max(rows, columns) · machine epsilon · the largest count as zero
    /// (spec section 6.1).
    /// </summary>
    public int Rank() => Singular.Count(s => s > Tolerance());

    /// <summary>Largest singular value over the smallest, or infinity when the matrix is rank deficient.</summary>
    public double Condition() => Rank() < Singular.Length ? double.PositiveInfinity : Singular[0] / Singular[^1];

    /// <summary>The minimum-norm least squares solution of A·x = b, using only singular values above the rank tolerance.</summary>
    public double[] Solve(double[] b)
    {
        var m = U.GetLength(0);
        var n = Singular.Length;
        if (b.Length != m) throw new ArgumentException("The right-hand side does not match the matrix.", nameof(b));

        var tol = Tolerance();
        var x = new double[n];
        for (var j = 0; j < n; j++)
        {
            if (Singular[j] <= tol) continue;
            double dot = 0;
            for (var k = 0; k < m; k++) dot += U[k, j] * b[k];
            var f = dot / Singular[j];
            for (var i = 0; i < n; i++) x[i] += f * V[i, j];
        }

        return x;
    }

    /// <summary>(AᵀA)⁻¹ = V·Σ⁻²·Vᵀ, or null when the matrix is rank deficient.</summary>
    public double[,]? InverseNormal()
    {
        var n = Singular.Length;
        if (Rank() < n) return null;

        var c = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                double sum = 0;
                for (var k = 0; k < n; k++) sum += V[i, k] * V[j, k] / (Singular[k] * Singular[k]);
                c[i, j] = sum;
            }

        return c;
    }

    private double Tolerance() => Math.Max(U.GetLength(0), Singular.Length) * Epsilon * (Singular.Length == 0 ? 0 : Singular[0]);
}
