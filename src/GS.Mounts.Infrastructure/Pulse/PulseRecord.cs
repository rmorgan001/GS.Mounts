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

namespace GS.Mounts.Infrastructure.Pulse;

/// <summary>One pulse, for the chart and the log (spec section 8).</summary>
/// <param name="Axis">Axis pulsed.</param>
/// <param name="RequestedMilliseconds">Length asked for.</param>
/// <param name="ActualMilliseconds">
/// Time between the start and the restore reaching the mount; for a pulse made as a goto, the length its movement is
/// worth at the guide rate.
/// </param>
/// <param name="GuideRateDegreesPerSecond">Signed guide rate.</param>
/// <param name="Rejected">The pulse did not run as requested.</param>
/// <param name="BacklashMilliseconds">The part of the length added to take up backlash.</param>
/// <param name="Refused">The mount refused the start, or did not answer it.</param>
/// <param name="ElapsedMilliseconds">How long the pulse took, where that is not its actual length.</param>
/// <param name="ReceivedTicks">When the request reached the server, by the slot's clock; 0 if not taken.</param>
/// <param name="LockedTicks">When the pointing layer held the lock the start needs; 0 if not taken.</param>
/// <param name="QueuedTicks">When the job was handed to the worker; 0 if it never was.</param>
/// <param name="WokeTicks">When the worker thread woke for it; 0 if it did not.</param>
/// <param name="SentTicks">When the start command left for the mount; 0 if it was not sent.</param>
public sealed record PulseRecord(
    Axis Axis, int RequestedMilliseconds, double ActualMilliseconds, double GuideRateDegreesPerSecond, bool Rejected,
    int BacklashMilliseconds = 0, bool Refused = false, double? ElapsedMilliseconds = null,
    long ReceivedTicks = 0, long LockedTicks = 0, long QueuedTicks = 0, long WokeTicks = 0, long SentTicks = 0);

/// <summary>How a cancelled pulse ends.</summary>
public enum PulseEnd
{
    /// <summary>Restore the tracking rate: an abort or a disconnect.</summary>
    Restore,
    /// <summary>Stop the axis and do not restart tracking: shutdown, suspend or emergency stop.</summary>
    StopAxis
}
