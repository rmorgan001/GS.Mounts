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

namespace GS.Mounts.Core.Astronomy;

/// <summary>Standard tracking rates, matching GSServer's defaults.</summary>
public static class TrackingRates
{
    /// <summary>Hour-angle rate in arcseconds per SI second.</summary>
    public static double ArcsecondsPerSecond(TrackingRate rate) => rate switch
    {
        TrackingRate.Sidereal => 15.0410671787,
        TrackingRate.Lunar => 14.685,
        TrackingRate.Solar => 15.0,
        TrackingRate.King => 15.0369,
        _ => throw new ArgumentOutOfRangeException(nameof(rate), rate, "Unknown tracking rate")
    };
}

/// <summary>
/// The speeds a mount tracks at, in arcseconds of hour angle a second. The figures a user has not changed are
/// GSServer's.
/// </summary>
public sealed record BaseTrackingRates(
    double Sidereal = 15.0410671787, double Lunar = 14.685, double Solar = 15.0, double King = 15.0369)
{
    /// <summary>The speed for a rate.</summary>
    public double For(TrackingRate rate) => rate switch
    {
        TrackingRate.Sidereal => Sidereal,
        TrackingRate.Lunar => Lunar,
        TrackingRate.Solar => Solar,
        TrackingRate.King => King,
        _ => throw new ArgumentOutOfRangeException(nameof(rate), rate, "Unknown tracking rate")
    };
}
