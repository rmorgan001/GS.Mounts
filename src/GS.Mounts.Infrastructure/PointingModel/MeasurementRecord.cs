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

    /// <summary>The frame it belongs to was given up: it is kept but never fitted with a newer one.</summary>
    Superseded,
}

/// <summary>One sync as the service keeps it: a line of the points log (spec section 4).</summary>
public sealed record MeasurementRecord
{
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

    /// <summary>A later change to an earlier record (spec 10.1): the id of the record it changes, else null.</summary>
    public Guid? Changes { get; init; }
}
