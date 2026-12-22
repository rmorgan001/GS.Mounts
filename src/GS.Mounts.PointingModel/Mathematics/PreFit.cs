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
/// The pre-fit RMS of spec section 13, part 2: what is left over when only IH and ID are allowed, which is what single syncs
/// leave. It is the baseline the full fit's RMS is compared with.
/// </summary>
public static class PreFit
{
    /// <summary>The RMS of the on-sky error per axis in arcseconds after the best IH and ID alone, or null with fewer than two measurements.</summary>
    /// <param name="data">The measurements in use.</param>
    /// <param name="weights">The full fit's robust weights, so that before and after are measured alike; all full when null.</param>
    public static double? Rms(IReadOnlyList<PointingMeasurement> data, IReadOnlyList<double>? weights = null)
    {
        if (data.Count < 2) return null;
        // Least squares of the two columns IH and ID over eₓ and eᵧ together, by the 2×2 normal equations.
        double a = 0, b = 0, c = 0, p = 0, q = 0, total = 0, sum = 0;
        var rows = new List<(double[] Ex, double[] Ey, double X, double Y, double W)>(data.Count);
        foreach (var m in data)
        {
            var (ex, ey) = PointingModelEquations.Rows(m.HourAngle, m.Declination);
            var x = m.DeltaHourAngle * Math.Cos(m.Declination) * PointingModelEquations.ArcsecPerRadian;
            var y = m.DeltaDeclination * PointingModelEquations.ArcsecPerRadian;
            var w = weights is null ? 1 : weights[rows.Count];
            rows.Add((ex, ey, x, y, w));
            a += w * (ex[0] * ex[0] + ey[0] * ey[0]);
            b += w * (ex[0] * ex[1] + ey[0] * ey[1]);
            c += w * (ex[1] * ex[1] + ey[1] * ey[1]);
            p += w * (ex[0] * x + ey[0] * y);
            q += w * (ex[1] * x + ey[1] * y);
        }

        var det = a * c - b * b;
        if (!(Math.Abs(det) > 1e-12)) return null;
        var ih = (c * p - b * q) / det;
        var id = (a * q - b * p) / det;
        foreach (var (ex, ey, x, y, w) in rows)
        {
            var rx = x - ex[0] * ih - ex[1] * id;
            var ry = y - ey[0] * ih - ey[1] * id;
            total += w * (rx * rx + ry * ry);
            sum += w;
        }

        return Math.Sqrt(total / (2 * sum));
    }
}
