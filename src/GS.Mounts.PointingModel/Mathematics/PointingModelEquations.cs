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

/// <summary>The six-term model of spec section 5.1, in the on-sky form the engine fits. Terms are radians in the order of <see cref="PointingTerm"/>.</summary>
public static class PointingModelEquations
{
    /// <summary>Number of terms.</summary>
    public const int TermCount = 6;

    /// <summary>Arcseconds per radian.</summary>
    public const double ArcsecPerRadian = 206264.806247;

    /// <summary>
    /// The design coefficients of eₓ and eᵧ at the target's mechanical coordinates: eₓ = Δh cos δ and eᵧ = Δδ are each a sum
    /// of the six terms times these.
    /// </summary>
    public static (double[] Ex, double[] Ey) Rows(double hourAngle, double declination)
    {
        var (sinD, cosD) = Math.SinCos(declination);
        var (sinH, cosH) = Math.SinCos(hourAngle);
        return (
            [cosD, 0, 1, sinD, sinD * cosH, sinD * sinH],
            [0, 1, 0, 0, -sinH, cosH]);
    }

    /// <summary>The on-sky errors eₓ and eᵧ the terms predict at a position.</summary>
    public static (double Ex, double Ey) OnSky(ReadOnlySpan<double> terms, double hourAngle, double declination)
    {
        var (ex, ey) = Rows(hourAngle, declination);
        double sx = 0, sy = 0;
        for (var i = 0; i < TermCount; i++)
        {
            sx += ex[i] * terms[i];
            sy += ey[i] * terms[i];
        }

        return (sx, sy);
    }

    /// <summary>
    /// The mechanical errors Δh and Δδ the terms predict at a position (spec section 5.1). Δh divides by cos δ, so it is
    /// not defined at the pole; the engine fits the on-sky form and uses this only for display and tests.
    /// </summary>
    public static (double Hour, double Dec) Errors(ReadOnlySpan<double> terms, double hourAngle, double declination)
    {
        var (ex, ey) = OnSky(terms, hourAngle, declination);
        return (ex / Math.Cos(declination), ey);
    }
}
