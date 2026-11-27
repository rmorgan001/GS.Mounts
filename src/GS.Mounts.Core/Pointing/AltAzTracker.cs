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
/// Altazimuth tracking by prediction, as in GSServer: each update aims the axes at where the target will be
/// one interval from now.
/// </summary>
/// <param name="geometry">Axis geometry of an altazimuth mount.</param>
/// <param name="target">Where the mount pointed when tracking began.</param>
/// <param name="since">When that was.</param>
/// <param name="state">What to track.</param>
/// <param name="localSiderealHours">Local sidereal time of an instant.</param>
/// <param name="maximumRate">Fastest rate asked of an axis; near the zenith the ideal rate is unbounded.</param>
public sealed class AltAzTracker(
    AxisGeometry geometry, EquatorialCoordinates target, DateTime since, TrackingState state,
    Func<DateTime, double> localSiderealHours, double maximumRate = 4)
{
    /// <summary>GSServer's default time between updates.</summary>
    public static TimeSpan DefaultInterval { get; } = TimeSpan.FromMilliseconds(2500);

    /// <summary>Where the target is at an instant, moving by the tracking rate and its offsets.</summary>
    public EquatorialCoordinates TargetAt(DateTime utc)
    {
        var seconds = (utc.Ticks - since.Ticks) / (double)TimeSpan.TicksPerSecond;
        var (raOffset, decOffset) = Tracking.Offsets(state);
        // A body followed more slowly than the stars moves east among them.
        var drift = TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal)
                    - TrackingRates.ArcsecondsPerSecond(state.Rate) + raOffset;
        return new(
            Angles.Normalize24(target.RightAscensionHours + drift * seconds / 3600 / 15),
            target.DeclinationDegrees + decOffset * seconds / 3600);
    }

    /// <summary>The rates that bring the axes onto the target one interval after <paramref name="utc"/>.</summary>
    public AxisRates Rates(DateTime utc, AxisPosition mount, TimeSpan interval)
    {
        if (!state.Enabled) return default;
        var then = utc + interval;
        var position = TargetAt(then);
        var wanted = geometry.PrimaryFromHourAngle(
            SiderealTime.HourAngleHours(localSiderealHours(then), position.RightAscensionHours),
            position.DeclinationDegrees);

        double Rate(double to, double from)
        {
            // The short way round, so that crossing north does not unwind the azimuth.
            var difference = Angles.Normalize360(to - from + 180) - 180;
            return Math.Clamp(difference / interval.TotalSeconds, -maximumRate, maximumRate);
        }

        return new(Rate(wanted.Axis1Degrees, mount.Axis1Degrees), Rate(wanted.Axis2Degrees, mount.Axis2Degrees));
    }
}
