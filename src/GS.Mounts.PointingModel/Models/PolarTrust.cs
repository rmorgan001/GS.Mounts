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

/// <summary>A drift run of one star, kept as the reference that MA and ME must agree with (spec section 6.5).</summary>
/// <param name="HourAngle">The star's hour angle on the sky in the middle of the run, radians: the drift of a star on the sky does not depend on the pier side.</param>
/// <param name="MeasuredSlopeArcsecPerMinute">The drift rate of the run, arcseconds a minute. Its sign depends on the camera, so only its size is compared.</param>
/// <param name="SlopeStandardError">The standard error of that slope, arcseconds a minute.</param>
/// <param name="RefractionRateArcsecPerMinute">The signed rate at which refraction moves the star in declination at its altitude, added to the predicted rate before its size is taken.</param>
public sealed record DriftReference(
    double HourAngle, double MeasuredSlopeArcsecPerMinute, double SlopeStandardError, double RefractionRateArcsecPerMinute = 0);

/// <summary>One condition of Polar Trusted.</summary>
public enum PolarCondition
{
    /// <summary>The frame's reference is known to be continuous.</summary>
    Integrity,

    /// <summary>MA and ME are both determined.</summary>
    PolarTerms,

    /// <summary>No term is so large that the first-order equations are only approximate (spec section 5.3).</summary>
    SmallAngles,

    /// <summary>The syncs cover enough hour angle.</summary>
    Span,

    /// <summary>Enough syncs are included.</summary>
    Measurements,

    /// <summary>The model has predicted the latest syncs well.</summary>
    Predictions,

    /// <summary>MA and ME agree with a drift reference of this frame.</summary>
    Drift,

    /// <summary>The model is not flagged Suspect.</summary>
    Suspect,
}

/// <summary>Whether the polar terms may be quoted as a measurement, and what is missing if not.</summary>
/// <param name="Reached">Every condition holds.</param>
/// <param name="Missing">The conditions that do not, in the order of <see cref="PolarCondition"/>.</param>
/// <param name="PredictionRmsArcsec">RMS of the last predictions, or null when there are too few.</param>
/// <param name="DriftStatistic">The F statistic of the drift comparison, or null when there is no reference.</param>
/// <param name="DriftLimit">The 99% point it must stay under, or null when there is no reference.</param>
public sealed record PolarTrustResult(
    bool Reached, IReadOnlyList<PolarCondition> Missing, double? PredictionRmsArcsec, double? DriftStatistic, double? DriftLimit)
{
    /// <summary>Nothing is known yet.</summary>
    public static PolarTrustResult None { get; } = new(false, Enum.GetValues<PolarCondition>(), null, null, null);
}
