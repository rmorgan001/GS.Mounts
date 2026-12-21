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

/// <summary>The solution of one least squares problem.</summary>
/// <param name="X">The solution in the units of the unscaled columns.</param>
/// <param name="Covariance">(AᵀA)⁻¹ in those units, or null when the columns are rank deficient.</param>
/// <param name="Rank">Numerical rank of the column-scaled matrix.</param>
/// <param name="Condition">Normalised condition number: largest over smallest singular value of the column-scaled matrix; infinity when rank deficient.</param>
public sealed record LeastSquaresSolution(double[] X, double[,]? Covariance, int Rank, double Condition);

/// <summary>
/// Linear least squares by singular value decomposition of the column-scaled matrix (spec section 6.1): columns are
/// scaled to unit length before solving and the scale is undone for the results.
/// </summary>
public static class LeastSquaresSolver
{
    /// <summary>Solves A·x ≈ b. Rows are already divided by their uncertainties and weights.</summary>
    public static LeastSquaresSolution Solve(double[,] a, double[] b)
    {
        var m = a.GetLength(0);
        var n = a.GetLength(1);
        var scale = ColumnScales(a);

        // With fewer rows than columns, zero rows are added: they change neither the solution nor the rank.
        var rows = Math.Max(m, n);
        var scaled = new double[rows, n];
        for (var i = 0; i < m; i++)
            for (var j = 0; j < n; j++) scaled[i, j] = a[i, j] / scale[j];

        var rhs = new double[rows];
        Array.Copy(b, rhs, m);
        var svd = JacobiSvd.Decompose(scaled);
        var xs = svd.Solve(rhs);
        var x = new double[n];
        for (var j = 0; j < n; j++) x[j] = xs[j] / scale[j];

        var cov = svd.InverseNormal();
        if (cov is not null)
            for (var i = 0; i < n; i++)
                for (var j = 0; j < n; j++) cov[i, j] /= scale[i] * scale[j];

        return new LeastSquaresSolution(x, cov, svd.Rank(), svd.Condition());
    }

    /// <summary>Rank and normalised condition number of the column-scaled matrix, and the unscaled (AᵀA)⁻¹ when it has full rank.</summary>
    public static LeastSquaresSolution Analyse(double[,] a) => Solve(a, new double[a.GetLength(0)]);

    private static double[] ColumnScales(double[,] a)
    {
        var m = a.GetLength(0);
        var n = a.GetLength(1);
        var scale = new double[n];
        for (var j = 0; j < n; j++)
        {
            double sum = 0;
            for (var i = 0; i < m; i++) sum += a[i, j] * a[i, j];
            scale[j] = sum > 0 ? Math.Sqrt(sum) : 1;
        }

        return scale;
    }
}
