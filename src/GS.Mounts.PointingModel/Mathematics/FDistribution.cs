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

/// <summary>The F distribution's upper quantile, for the agreement tests of spec section 6.5 (F and not χ², because s² is estimated).</summary>
public static class FDistribution
{
    /// <summary>The value that an F(k, ν) variable stays under with the given probability, for example 0.99.</summary>
    public static double Quantile(double probability, double k, double nu)
    {
        if (!(probability > 0 && probability < 1) || k <= 0 || nu <= 0) return double.NaN;
        double low = 0, high = 1;
        while (Cdf(high, k, nu) < probability)
        {
            low = high;
            high *= 2;
            if (high > 1e12) return double.PositiveInfinity;
        }

        for (var i = 0; i < 200; i++)
        {
            var mid = (low + high) / 2;
            if (Cdf(mid, k, nu) < probability) low = mid; else high = mid;
        }

        return (low + high) / 2;
    }

    /// <summary>The probability that an F(k, ν) variable is at most x.</summary>
    public static double Cdf(double x, double k, double nu) =>
        x <= 0 ? 0 : RegularisedBeta(k * x / (k * x + nu), k / 2, nu / 2);

    // The regularised incomplete beta function I_x(a, b) by the continued fraction of Numerical Recipes.
    private static double RegularisedBeta(double x, double a, double b)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        var front = Math.Exp(LogGamma(a + b) - LogGamma(a) - LogGamma(b) + a * Math.Log(x) + b * Math.Log(1 - x));
        return x < (a + 1) / (a + b + 2)
            ? front * Fraction(x, a, b) / a
            : 1 - front * Fraction(1 - x, b, a) / b;
    }

    private static double Fraction(double x, double a, double b)
    {
        const double tiny = 1e-300;
        double c = 1, d = 1 - (a + b) * x / (a + 1);
        if (Math.Abs(d) < tiny) d = tiny;
        d = 1 / d;
        var h = d;
        for (var m = 1; m <= 500; m++)
        {
            var m2 = 2 * m;
            var even = m * (b - m) * x / ((a + m2 - 1) * (a + m2));
            d = 1 + even * d;
            if (Math.Abs(d) < tiny) d = tiny;
            c = 1 + even / c;
            if (Math.Abs(c) < tiny) c = tiny;
            d = 1 / d;
            h *= d * c;
            var odd = -(a + m) * (a + b + m) * x / ((a + m2) * (a + m2 + 1));
            d = 1 + odd * d;
            if (Math.Abs(d) < tiny) d = tiny;
            c = 1 + odd / c;
            if (Math.Abs(c) < tiny) c = tiny;
            d = 1 / d;
            var delta = d * c;
            h *= delta;
            if (Math.Abs(delta - 1) < 1e-14) break;
        }

        return h;
    }

    // Lanczos approximation.
    private static double LogGamma(double z)
    {
        double[] g = [676.5203681218851, -1259.1392167224028, 771.32342877765313, -176.61502916214059, 12.507343278686905, -0.13857109526572012, 9.9843695780195716e-6, 1.5056327351493116e-7];
        if (z < 0.5) return Math.Log(Math.PI / Math.Abs(Math.Sin(Math.PI * z))) - LogGamma(1 - z);
        z -= 1;
        var x = 0.99999999999980993;
        for (var i = 0; i < 8; i++) x += g[i] / (z + i + 1);
        var t = z + 8 - 0.5;
        return 0.5 * Math.Log(2 * Math.PI) + (z + 0.5) * Math.Log(t) - t + Math.Log(x);
    }
}
