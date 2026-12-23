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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>Whether a measurement is used in the fit, and if not why (spec section 4).</summary>
public enum Inclusion
{
    /// <summary>Used.</summary>
    Included,

    /// <summary>Taken while the frame's reference was uncertain; joins the fit once it is resolved.</summary>
    Provisional,

    /// <summary>The user set it aside.</summary>
    User,

    /// <summary>Far off the model made without it (spec section 7.3): over 10′, or six scale units. Kept, and let back in if the data later agree.</summary>
    Gross,

    /// <summary>Does not fit its neighbours (spec section 7.3): its leave-one-out residual is over four scale units.</summary>
    Outlier,

    /// <summary>The frame it belongs to was given up: it is kept but never fitted with a newer one.</summary>
    Superseded,

    /// <summary>The target was under the lowest altitude setting.</summary>
    BelowAltitude,

    /// <summary>The target was within half a degree of the pole.</summary>
    NearPole,

    /// <summary>A newer sync was taken close by, soon after.</summary>
    Duplicate,

    /// <summary>Over the fitted-measurement limit.</summary>
    AgedOut,
}

/// <summary>What refraction was at a sync, and what it asks of the target (spec section 8).</summary>
/// <param name="TargetRefracted">The target already had it, so none is added.</param>
/// <param name="HourAngle">How far it moves the mechanical hour angle of the target, radians.</param>
/// <param name="Declination">How far it moves the mechanical declination of the target, radians.</param>
/// <param name="AppliedArcsec">The size of the move on the sky, arcseconds.</param>
/// <param name="TemperatureC">The site's temperature then.</param>
/// <param name="PressureHPa">The pressure of the standard atmosphere at the site's elevation.</param>
/// <param name="Routine">What worked it out.</param>
public sealed record RefractionRecord(
    bool TargetRefracted, double HourAngle, double Declination, double AppliedArcsec, double TemperatureC, double PressureHPa, string Routine);

/// <summary>One sync as the service keeps it: a line of the points log (spec section 4).</summary>
public sealed record MeasurementRecord
{
    /// <summary>The series a copy brought this sync from, or null for one taken in its own series.</summary>
    public Guid? CopiedFrom { get; init; }

    /// <summary>Unique per measurement.</summary>
    public Guid Id { get; init; }

    /// <summary>When the sync finished.</summary>
    public DateTimeOffset Utc { get; init; }

    /// <summary>The frame it belongs to.</summary>
    public Guid FrameId { get; init; }

    /// <summary>Local apparent sidereal time of the sync, radians.</summary>
    public double SiderealRad { get; init; }

    /// <summary>The target as the client sent it.</summary>
    public EquatorialCoordinates Client { get; init; }

    /// <summary>The target as the sync used it.</summary>
    public EquatorialCoordinates Topocentric { get; init; }

    /// <summary>The raw counts, U − O, for both axes.</summary>
    public long[] RawCounts { get; init; } = [0, 0];

    /// <summary>The raw angles, degrees, for both axes.</summary>
    public double[] RawDegrees { get; init; } = [0, 0];

    /// <summary>Mechanical hour angle hₘ of the target, radians.</summary>
    public double HourAngle { get; init; }

    /// <summary>Mechanical declination δₘ of the target, radians.</summary>
    public double Declination { get; init; }

    /// <summary>Δh of the raw reading against the target, radians.</summary>
    public double DeltaHourAngle { get; init; }

    /// <summary>Δδ of the raw reading against the target, radians.</summary>
    public double DeltaDeclination { get; init; }

    /// <summary>The telescope was through the pole.</summary>
    public bool Flipped { get; init; }

    /// <summary>The pier side as ASCOM numbers it.</summary>
    public int PierSide { get; init; }

    /// <summary>Uncertainty of each axis, arcseconds.</summary>
    public double UncertaintyArcsec { get; init; }

    /// <summary>Whether it is used.</summary>
    public Inclusion Inclusion { get; init; }

    /// <summary>The model's prediction of the on-sky error before this point was added, arcseconds, when there was one: eₓ then eᵧ.</summary>
    public double[]? PredictionArcsec { get; init; }

    /// <summary>Refraction at the sync, or null when nothing was there to work it out.</summary>
    public RefractionRecord? Refraction { get; init; }

    /// <summary>The person chose to keep it: outlier detection never sets it aside.</summary>
    public bool Pinned { get; init; }

    /// <summary>A later change to an earlier record (spec 10.1): the id of the record it changes, else null.</summary>
    public Guid? Changes { get; init; }
}
