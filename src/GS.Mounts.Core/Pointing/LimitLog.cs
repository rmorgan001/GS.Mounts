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
using System.Collections.Concurrent;
using System.Globalization;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>What took a mount past a limit.</summary>
internal enum LimitCause
{
    /// <summary>Tracking, with nothing moved by command.</summary>
    Tracking,
    /// <summary>An axis moved by command.</summary>
    Move,
    /// <summary>Tracking on one axis, while the other was moved by command.</summary>
    TrackingDuringMove,
    /// <summary>Tracking, in the settle time at the end of a slew.</summary>
    Settling
}

/// <summary>A stop at a limit: what was at hand as it was found, for the log to be written from later.</summary>
/// <param name="Kind">The limit.</param>
/// <param name="At">The mount angles that were past it.</param>
/// <param name="Before">The look at the mount before that one, and its time.</param>
/// <param name="Cause">What was moving the mount.</param>
/// <param name="Rate1">The rate axis 1 was moved at by command, degrees a second.</param>
/// <param name="Rate2">The same of axis 2.</param>
/// <param name="Asked">Who asked for what was moving it.</param>
/// <param name="Park">The name of the position the mount then parks at; null for one that is only stopped.</param>
/// <param name="Options">The options in force.</param>
/// <param name="SentAt">The layer's clock just before the stop was sent.</param>
internal sealed record LimitStop(
    LimitKind Kind, AxisPosition At, (AxisPosition At, DateTime Utc)? Before, LimitCause Cause, double Rate1,
    double Rate2, string Asked, string? Park, PointingOptions Options, long SentAt);

/// <summary>
/// The log's two lines on a limit that stops the mount: what was moving it and who asked, then where it came to rest.
/// It stops nothing and asks the mount nothing.
/// </summary>
/// <remarks>
/// A line must never delay a stop. So what is known is only put in a queue, with the layer's lock held, and the words
/// are made and written by <see cref="Flush"/>, which is called with no lock held. All but that one are called with the
/// layer's lock held.
/// </remarks>
/// <param name="time">The layer's clock.</param>
/// <param name="write">Writes a line: its name and its words.</param>
internal sealed class LimitLog(TimeProvider time, Action<string, string> write)
{
    // A stop whose second line is still to come.
    private sealed class Watch(LimitStop stop)
    {
        public LimitStop Stop { get; } = stop;
        public bool[] Rested { get; } = new bool[2];
        // When both axes had been found at rest.
        public long? RestedAt { get; set; }
    }

    private readonly ConcurrentQueue<(string Method, Func<string> Line)> _queue = new();
    private readonly Lock _writing = new();
    private Watch? _watch;

    /// <summary>The last look at where the mount stands, and its time.</summary>
    public (AxisPosition At, DateTime Utc)? Last { get; private set; }

    /// <summary>A stop has been sent, and it is not yet known where the mount came to rest.</summary>
    public bool Watching => _watch is not null;

    /// <summary>Both axes have come to rest, and only the place is wanting.</summary>
    public bool WantsPlace => _watch is { RestedAt: not null };

    /// <summary>The mount was seen here.</summary>
    public void Look(AxisPosition at, DateTime utc) => Last = (at, utc);

    /// <summary>A limit has stopped the mount: the stop has been sent.</summary>
    public void Stopped(LimitStop stop)
    {
        Moved();
        _queue.Enqueue(("LimitStop", () => StopLine(stop)));
        _watch = new Watch(stop);
    }

    /// <summary>An axis has been found at rest.</summary>
    public void Rested(Axis axis)
    {
        if (_watch is not { RestedAt: null } watch) return;
        watch.Rested[(int)axis] = true;
        if (watch.Rested[0] && watch.Rested[1]) watch.RestedAt = time.GetTimestamp();
    }

    /// <summary>
    /// Where the mount stands. It ends the watch if it was measured once both axes had come to rest.
    /// </summary>
    /// <param name="at">Mount angles, or null if they could not be read.</param>
    /// <param name="sentAt">When the poll that measured them was sent; null for angles read just now.</param>
    public void Place(AxisPosition? at, long? sentAt)
    {
        if (_watch is not { RestedAt: { } rested } || sentAt <= rested) return;
        AtRest(at);
    }

    /// <summary>
    /// The mount has been told to move, or its counters have been set: where it is from now on is not where the limit
    /// stopped it.
    /// </summary>
    public void Moved()
    {
        if (_watch is not { Stop: var stop } watch) return;
        if (watch.RestedAt is not null)
        {
            AtRest(null);
            return;
        }
        var after = time.GetElapsedTime(stop.SentAt);
        _watch = null;
        _queue.Enqueue(("LimitRest", () =>
            $"Limit: {LimitWords.Name(stop.Kind)}, commanded again before it was at rest | After: {Seconds(after)}"));
    }

    /// <summary>
    /// The mount is being let go of: where it comes to rest will not be known, and nothing more is queued for it.
    /// </summary>
    public void Close() => _watch = null;

    /// <summary>
    /// Writes what is queued, in order. A thread that finds another writing leaves it to that one. It never throws.
    /// </summary>
    public void Flush()
    {
        // Looked at again after letting go: a line queued as the last one was written may have found the lock taken.
        while (!_queue.IsEmpty && _writing.TryEnter())
        {
            try
            {
                while (_queue.TryDequeue(out var next)) Write(next.Method, next.Line);
            }
            finally
            {
                _writing.Exit();
            }
        }
    }

    private void Write(string method, Func<string> line)
    {
        try
        {
            write(method, line());
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("Noting a limit: {0}", e.Message);
        }
    }

    private void AtRest(AxisPosition? at)
    {
        if (_watch is not { Stop: var stop, RestedAt: { } rested }) return;
        var took = time.GetElapsedTime(stop.SentAt, rested);
        _watch = null;
        _queue.Enqueue(("LimitRest", () =>
        {
            var past = at is { } there ? Number(PastBy(stop, there)) : "";
            return $"Limit: {LimitWords.Name(stop.Kind)}, at rest | Axes: {Axes(at)} | Past: {past} | "
                   + $"Took: {Seconds(took)}";
        }));
    }

    // ---- The words ---------------------------------------------------------------------------------------
    // By the options in force at the stop: they may have been changed since.

    private static string StopLine(LimitStop stop)
    {
        var geometry = new AxisGeometry(stop.Options.Geometry);
        var app = geometry.MountToApp(stop.At);
        // With no sidereal time, the right ascension is the hour angle backwards.
        var hourAngle = Angles.Normalize12(-geometry.ToEquatorial(app, 0).RightAscensionHours);
        // As the log's other lines name a side. An altazimuth mount has none.
        var side = stop.Options.Geometry.Mode == AlignmentMode.AltAz ? PierSide.Unknown : geometry.SideOfPier(app);
        var allowance = stop.Kind is LimitKind.HourAngleEast or LimitKind.HourAngleWest
            ? Given(stop.Options.TrackingLimitDegrees)
            : "none";
        var before = stop.Before is { } last
            ? $"{Axes(last.At)} at {last.Utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)}"
            : "";
        var move = $"Move {Given(stop.Rate1)}, {Given(stop.Rate2)}";
        var by = stop.Cause switch
        {
            LimitCause.Tracking => "Tracking",
            LimitCause.Move => move,
            LimitCause.TrackingDuringMove => $"Tracking during {move}",
            _ => "Settling"
        };
        return string.Join(" | ",
            $"Limit: {LimitWords.Name(stop.Kind)} passed",
            $"Setting: {Given(Setting(stop))}",
            $"Allowance: {allowance}",
            $"Past: {Number(PastBy(stop, stop.At))}",
            $"Axes: {Axes(stop.At)}",
            $"HourAngle: {Number(hourAngle)} h",
            $"Altitude: {Number(geometry.ToHorizontal(app).AltitudeDegrees)}",
            $"Side: pier{side}",
            $"Before: {before}",
            $"By: {by}",
            $"Asked: {stop.Asked}",
            $"Done: {(stop.Park is { } park ? $"stopped, then to park at {park}" : "stopped")}");
    }

    // The limit's own setting; for axis 2 the end of its travel that was passed.
    private static double? Setting(LimitStop stop)
    {
        var geometry = stop.Options.Geometry;
        return stop.Kind switch
        {
            LimitKind.Horizon => stop.Options.MinimumAltitudeDegrees,
            LimitKind.HourAngleEast => geometry.HourAngleLimitEastDegrees,
            LimitKind.HourAngleWest => geometry.HourAngleLimitWestDegrees,
            LimitKind.Axis1 => geometry.AxisLimitXDegrees,
            _ => stop.At.Axis2Degrees > geometry.UpperLimitYDegrees
                ? geometry.UpperLimitYDegrees
                : geometry.LowerLimitYDegrees
        };
    }

    private static double PastBy(LimitStop stop, AxisPosition at) => LimitExcess.PastBy(
        new AxisGeometry(stop.Options.Geometry), at, stop.Kind, stop.Options.MinimumAltitudeDegrees);

    // Every number is written the same whatever this computer's region.
    private static string Given(double? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string Number(double value) => value.ToString("F4", CultureInfo.InvariantCulture);

    private static string Axes(AxisPosition? at) =>
        at is { } there ? $"{Number(there.Axis1Degrees)}, {Number(there.Axis2Degrees)}" : "";

    private static string Seconds(TimeSpan time) =>
        time.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture) + " s";
}
