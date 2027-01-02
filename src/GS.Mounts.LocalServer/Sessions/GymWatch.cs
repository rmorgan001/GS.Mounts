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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>One move of a run.</summary>
/// <param name="From">Where it began, in mount angles.</param>
/// <param name="To">Where it is to end, in mount angles.</param>
/// <param name="Expected">How long it should take.</param>
/// <param name="StopsBefore">The count of stops when it was sent.</param>
/// <param name="Connection">The connection it was sent over.</param>
/// <param name="Rate">How fast, for one that is braked at its end and may run on past it; 0 for one that ends by itself.</param>
public sealed record GymLeg(
    AxisPosition From, AxisPosition To, TimeSpan Expected, long StopsBefore, object Connection, double Rate = 0);

/// <summary>Looks at one move, reading by reading, for a reason to end the run.</summary>
/// <param name="leg">The move.</param>
public sealed class GymWatch(GymLeg leg)
{
    /// <summary>How far off the checked path the mount may be, in degrees.</summary>
    public const double OffPath = 1;

    /// <summary>How long an axis told to move may stand still.</summary>
    public static readonly TimeSpan StandsStill = TimeSpan.FromSeconds(3);

    /// <summary>What a move may take beyond twice its time.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    // An axis has gone on once it has turned this far, in degrees, and has arrived when it is this near.
    private const double Moved = 0.01, Arrived = 0.05;
    // The pointing layer corrects the last of a move, which may go back a little.
    private const double Settling = 0.05;

    private readonly Progress _axis1 = new(leg.From.Axis1Degrees, leg.To.Axis1Degrees, leg.Rate);
    private readonly Progress _axis2 = new(leg.From.Axis2Degrees, leg.To.Axis2Degrees, leg.Rate);
    private double? _leastMargin;

    /// <summary>Looks at a reading.</summary>
    /// <param name="now">The mount, or null if it is no longer connected.</param>
    /// <param name="limits">The limits as they are saved at this moment.</param>
    /// <param name="since">The time since the axes were told to move.</param>
    /// <returns>Why the run must end, or <see cref="GymEnd.None"/>.</returns>
    public GymEnd Look(GymMountInfo? now, GymLimits limits, TimeSpan since)
    {
        if (now is not { Linked: true } || !ReferenceEquals(now.Connection, leg.Connection)) return GymEnd.LinkLost;
        // Before the count of stops: a fault stops the mount, and says more.
        if (now.Fault is not null) return GymEnd.Fault;
        if (now.Stops != leg.StopsBefore) return GymEnd.Stopped;
        var (x, y) = (now.At.Axis1Degrees, now.At.Axis2Degrees);
        if (now.Stale || !double.IsFinite(x) || !double.IsFinite(y)) return GymEnd.Stale;

        // A move that began past a limit only leaves it: it may never be further past than it was. That is worked out
        // once, so that a limit moved since is not taken to be one the move began past.
        _leastMargin ??= Math.Min(0, limits.Margin(leg.From) ?? 0) - Settling;
        if (limits.Margin(now.At) < _leastMargin) return GymEnd.PastLimit;
        if (_axis1.Off(x) > OffPath || _axis2.Off(y) > OffPath) return GymEnd.LeftPath;

        if (_axis1.StandsStill(x, since) || _axis2.StandsStill(y, since)) return GymEnd.NotMoving;
        if (since > 2 * leg.Expected + Grace) return GymEnd.TooLong;
        // Last, as the others must stop the mount at once.
        return now.OtherClient ? GymEnd.OtherClient : GymEnd.None;
    }

    /// <summary>The mount brakes in the usual way, and is not stopped at once.</summary>
    public static bool IsMild(GymEnd end) => end is GymEnd.OtherClient or GymEnd.PageLeft or GymEnd.NotWatching;

    // How one axis gets on.
    private sealed class Progress(double from, double to, double rate)
    {
        // Past the end of a steady move all of its room is on the path, and no more.
        private readonly double _low = Math.Min(from, to) - (to < from ? Beyond(rate) : 0),
            _high = Math.Max(from, to) + (to > from ? Beyond(rate) : 0);
        private readonly bool _steady = rate > 0 && Math.Abs(to - from) > Arrived;
        private double _at = from, _paced = from;
        private TimeSpan _when, _pacedWhen;

        private static double Beyond(double rate) => rate > 0 ? GymSteady.Room(rate) - OffPath : 0;

        public double Off(double at) => Math.Max(_low - at, at - _high);

        public bool StandsStill(double at, TimeSpan since)
        {
            if (Math.Abs(at - _at) >= Moved) (_at, _when) = (at, since);
            // One that is held back turns, and yet not as it was told to.
            if (_steady && since - _pacedWhen >= GymWatch.StandsStill)
            {
                if (Math.Abs(at - _paced) < rate * (since - _pacedWhen).TotalSeconds / 2) return true;
                (_paced, _pacedWhen) = (at, since);
            }
            return Math.Abs(to - at) > Arrived && since - _when >= GymWatch.StandsStill;
        }
    }
}
