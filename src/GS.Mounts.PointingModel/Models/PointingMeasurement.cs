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
namespace GS.Mounts.PointingModel.Models;

/// <summary>
/// One sync as the engine sees it. Angles are radians. The position is the <b>target's</b> mechanical coordinates
/// (hₘ, δₘ), the true position (spec sections 2 and 5.1); the errors are raw minus target.
/// </summary>
/// <param name="HourAngle">Target mechanical hour angle hₘ.</param>
/// <param name="Declination">Target mechanical declination δₘ.</param>
/// <param name="DeltaHourAngle">Δh = hₘ(raw) − hₘ(target), wrapped.</param>
/// <param name="DeltaDeclination">Δδ = δₘ(raw) − δₘ(target).</param>
/// <param name="SigmaArcsec">The measurement's uncertainty on each axis, in arcseconds, from its source (spec section 7.1).</param>
/// <param name="Weight">Robust weight, 1 until robust fitting sets it (spec section 7.2); it enters the sum of squares once.</param>
public sealed record PointingMeasurement(
    double HourAngle,
    double Declination,
    double DeltaHourAngle,
    double DeltaDeclination,
    double SigmaArcsec,
    double Weight = 1.0)
{
    /// <summary>The on-sky error in the RA direction, eₓ = Δh cos δₘ, in radians.</summary>
    public double OnSkyRa => DeltaHourAngle * Math.Cos(Declination);

    /// <summary>The target's hour angle in the sky: a mount that has gone through the pole (cos δₘ below 0) is half a turn from it.</summary>
    public double SkyHourAngle => Math.Cos(Declination) < 0 ? HourAngle + Math.PI : HourAngle;
}
