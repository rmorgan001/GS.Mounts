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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>
/// What a sync to coordinates measured, for the pointing model (spec section 4): the mount's own reading against the target it was
/// told, in the mechanical coordinates of spec section 2. Raised once the counters have been written.
/// </summary>
/// <param name="Utc">When the sync finished.</param>
/// <param name="SiderealHours">Local apparent sidereal time the sync used.</param>
/// <param name="Client">The target as the client sent it.</param>
/// <param name="Topocentric">The target as the sync used it.</param>
/// <param name="Mount">The mount angles when the sync arrived, before the axes stopped.</param>
/// <param name="Raw">The same reading as application angles.</param>
/// <param name="PierSide">The pier side at that reading.</param>
/// <param name="Flipped">The reading is the telescope through the pole (declination axis beyond 90°). Never for an altazimuth mount.</param>
/// <param name="TargetHourAngle">Mechanical hour angle hₘ of the target (radians, west positive): the hour angle, plus π when flipped.</param>
/// <param name="TargetDeclination">Mechanical declination δₘ of the target (radians): the declination, or π less it when flipped.</param>
/// <param name="DeltaHourAngle">Δh = hₘ(reading) − hₘ(target), wrapped to ±π (radians).</param>
/// <param name="DeltaDeclination">Δδ = δₘ(reading) − δₘ(target) (radians).</param>
public sealed record SyncCapture(
    DateTimeOffset Utc, double SiderealHours, EquatorialCoordinates Client, EquatorialCoordinates Topocentric,
    AxisPosition Mount, AxisPosition Raw, PierSide PierSide, bool Flipped, double TargetHourAngle, double TargetDeclination,
    double DeltaHourAngle, double DeltaDeclination)
{
    /// <summary>The conversion made for this sync had refraction in it, so nothing later may add it again.</summary>
    public bool TargetRefracted { get; init; }

    /// <summary>How far an axis ran on after the mount said it had stopped, the larger of the two, in seconds of arc.</summary>
    public double CoastArcsec { get; init; }

    /// <summary>The person synced from the web page or phone, having centred by eye, and not through a client program.</summary>
    public bool ByHand { get; init; }
}
