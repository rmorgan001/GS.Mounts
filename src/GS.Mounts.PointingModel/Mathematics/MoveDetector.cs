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

/// <summary>The thresholds of move detection (spec section 7.4). Like every threshold they are settings.</summary>
public sealed class MoveDetectionSettings
{
    /// <summary>Two misses are one move only when their mechanical errors point within this many degrees of each other.</summary>
    public double MaxAngleDegrees { get; init; } = 45;

    /// <summary>With the prompt unanswered, this many further disagreeing syncs start a new frame.</summary>
    public int DisagreeingBeforeNewFrame { get; init; } = 2;

    /// <summary>A frame that never reached Fitted is consistent when every leftover of its IH/ID-only fit is under this, arcseconds...</summary>
    public double ConsistentFloorArcsec { get; init; } = 180;

    /// <summary>...or under this many σ, whichever is larger.</summary>
    public double ConsistentSigmas { get; init; } = 3;
}

/// <summary>Tells a moved mount from a bad sync, and a frame that holds together from one that does not (spec sections 3.3 and 7.4).</summary>
public static class MoveDetector
{
    /// <summary>
    /// Whether two prediction errors point the same way in the mechanical frame. The on-sky eₓ = Δh cos δₘ changes sign with the pier
    /// side (cos δₘ is negative when flipped), so the mechanical direction is (sign(cos δₘ) · eₓ, eᵧ): a clutch slip seen from both
    /// sides gives the same direction here and opposite ones on the sky.
    /// </summary>
    /// <param name="first">The first sync's prediction error (eₓ, eᵧ), arcseconds.</param>
    /// <param name="firstDeclination">Its mechanical declination, radians.</param>
    /// <param name="second">The second's.</param>
    /// <param name="secondDeclination">Its mechanical declination, radians.</param>
    /// <param name="maxAngleDegrees">The widest angle between them that still counts as one direction.</param>
    public static bool SameDirection(
        double[] first, double firstDeclination, double[] second, double secondDeclination, double maxAngleDegrees = 45)
    {
        var (ax, ay) = (Math.Sign(Math.Cos(firstDeclination)) * first[0], first[1]);
        var (bx, by) = (Math.Sign(Math.Cos(secondDeclination)) * second[0], second[1]);
        var (la, lb) = (Math.Sqrt(ax * ax + ay * ay), Math.Sqrt(bx * bx + by * by));
        if (la == 0 || lb == 0) return false;
        return (ax * bx + ay * by) / (la * lb) >= Math.Cos(maxAngleDegrees * Math.PI / 180);
    }

    /// <summary>
    /// For a frame that never reached Fitted, so that nothing can predict its syncs: fits the index errors alone (IH and ID) to every
    /// measurement of the frame, the earlier valid ones and the provisional ones together. A move between the two groups shows as a step
    /// and fails. The floor is 180″ because the fit also leaves a few arcminutes of any real polar error.
    /// </summary>
    /// <param name="data">The frame's measurements.</param>
    /// <param name="settings">The thresholds.</param>
    /// <returns>Whether every leftover is under max(3σ, 180″).</returns>
    public static bool Consistent(IReadOnlyList<PointingMeasurement> data, MoveDetectionSettings? settings = null)
    {
        settings ??= new MoveDetectionSettings();
        if (data.Count == 0) return true;
        const double arc = PointingModelEquations.ArcsecPerRadian;
        // eₓ = IH cos δ and eᵧ = ID: least squares in each axis alone, the same σ for all.
        double sumCosEx = 0, sumCos2 = 0, sumEy = 0;
        foreach (var m in data)
        {
            var cos = Math.Cos(m.Declination);
            sumCosEx += cos * m.DeltaHourAngle * cos * arc;
            sumCos2 += cos * cos;
            sumEy += m.DeltaDeclination * arc;
        }

        var ih = sumCos2 > 0 ? sumCosEx / sumCos2 : 0;
        var id = sumEy / data.Count;
        return data.All(m =>
        {
            var cos = Math.Cos(m.Declination);
            var limit = Math.Max(settings.ConsistentSigmas * m.SigmaArcsec, settings.ConsistentFloorArcsec);
            return Math.Abs(m.DeltaHourAngle * cos * arc - ih * cos) <= limit && Math.Abs(m.DeltaDeclination * arc - id) <= limit;
        });
    }
}
