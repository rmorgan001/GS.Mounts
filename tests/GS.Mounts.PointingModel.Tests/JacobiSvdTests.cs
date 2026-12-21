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
using System.Text.Json;
using GS.Mounts.PointingModel.Mathematics;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

public sealed class JacobiSvdTests
{
    private static double[,] Matrix(int rows, int cols, params double[] rowMajor)
    {
        var m = new double[rows, cols];
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < cols; j++) m[i, j] = rowMajor[i * cols + j];
        return m;
    }

    [Fact]
    public void A_diagonal_matrix_gives_its_entries_as_singular_values_in_descending_order()
    {
        var svd = JacobiSvd.Decompose(Matrix(3, 3, 2, 0, 0, 0, 5, 0, 0, 0, 3));
        svd.Singular.ShouldBe([5, 3, 2], 1e-12);
    }

    [Fact]
    public void The_factors_rebuild_the_matrix_and_are_orthonormal()
    {
        var rng = new Random(7);
        var a = new double[12, 5];
        for (var i = 0; i < 12; i++)
            for (var j = 0; j < 5; j++) a[i, j] = rng.NextDouble() * 4 - 2;
        var svd = JacobiSvd.Decompose(a);

        for (var i = 0; i < 12; i++)
            for (var j = 0; j < 5; j++)
            {
                var sum = 0.0;
                for (var k = 0; k < 5; k++) sum += svd.U[i, k] * svd.Singular[k] * svd.V[j, k];
                sum.ShouldBe(a[i, j], 1e-12);
            }

        for (var p = 0; p < 5; p++)
            for (var q = 0; q < 5; q++)
            {
                double uu = 0, vv = 0;
                for (var i = 0; i < 12; i++) uu += svd.U[i, p] * svd.U[i, q];
                for (var i = 0; i < 5; i++) vv += svd.V[i, p] * svd.V[i, q];
                uu.ShouldBe(p == q ? 1 : 0, 1e-12);
                vv.ShouldBe(p == q ? 1 : 0, 1e-12);
            }
    }

    [Fact]
    public void A_repeated_column_makes_the_matrix_rank_deficient_and_the_condition_number_infinite()
    {
        var svd = JacobiSvd.Decompose(Matrix(4, 3, 1, 2, 2, 3, 1, 1, 0, 4, 4, 5, 6, 6));
        svd.Rank().ShouldBe(2);
        svd.Condition().ShouldBe(double.PositiveInfinity);
    }

    [Fact]
    public void The_zero_matrix_has_rank_zero_and_solves_to_zero()
    {
        var svd = JacobiSvd.Decompose(new double[4, 2]);
        svd.Rank().ShouldBe(0);
        svd.Solve([1, 2, 3, 4]).ShouldBe([0, 0]);
    }

    [Fact]
    public void Solving_gives_the_least_squares_line()
    {
        // y = 1 + 2x through four points with one off by +-0.1, computed by hand: slope 2.01, intercept 1.01.
        var a = Matrix(4, 2, 1, 0, 1, 1, 1, 2, 1, 3);
        var x = JacobiSvd.Decompose(a).Solve([1.0, 3.1, 4.9, 7.1]);
        x[0].ShouldBe(1.01, 1e-12);
        x[1].ShouldBe(2.01, 1e-12);
    }

    private sealed record Case(string Name, int Rows, int Cols, double[] A, double[] B, double[] X, double[] S);

    [Fact]
    public void Solutions_and_singular_values_match_the_lapack_reference_fixtures()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "svd-fixtures.json");
        var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        cases.Length.ShouldBeGreaterThanOrEqualTo(5);

        foreach (var c in cases)
        {
            var svd = JacobiSvd.Decompose(Matrix(c.Rows, c.Cols, c.A));
            for (var i = 0; i < c.S.Length; i++)
                (Math.Abs(svd.Singular[i] - c.S[i]) / c.S[i]).ShouldBeLessThan(1e-10, $"{c.Name} singular value {i}");

            var x = svd.Solve(c.B);
            var scale = c.X.Max(Math.Abs);
            for (var i = 0; i < c.X.Length; i++)
                (Math.Abs(x[i] - c.X[i]) / scale).ShouldBeLessThan(1e-9, $"{c.Name} solution {i}");
        }
    }
}
