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
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>A sync that was refused; nothing was changed.</summary>
public sealed class SyncRefusedException(string message) : InvalidOperationException(message);

/// <summary>
/// Sync: tells the mount that it points somewhere else by redefining its axis positions (GSServer's sync
/// without an alignment model).
/// </summary>
/// <param name="geometry">Axis geometry.</param>
/// <param name="mount">Axis motion.</param>
/// <param name="position">Reads the present mount angles.</param>
/// <param name="requireUnparked">Throws if the mount is parked.</param>
/// <param name="isTracking">Reads whether tracking is on.</param>
/// <param name="setTracking">Switches tracking.</param>
/// <param name="pause">Waits for a time; returns false if cancelled first.</param>
/// <param name="limitDegrees">Largest change allowed on either axis, or null for no limit.</param>
/// <param name="stopTimeout">Longest wait for the axes to stop.</param>
/// <param name="redefine">Runs the writing of the axis positions, so that reads taken meanwhile can be told apart.</param>
public sealed class MountSync(
    AxisGeometry geometry, IAxisActuator mount, Func<AxisPosition> position, Action<string> requireUnparked,
    Func<bool> isTracking, Action<bool> setTracking, Func<TimeSpan, CancellationToken, bool> pause,
    double? limitDegrees, TimeSpan? stopTimeout = null, Action<Action>? redefine = null)
{
    /// <summary>Largest change a sync may make on either axis, or null for no limit.</summary>
    internal double? LimitDegrees { get; set; } = limitDegrees;

    /// <summary>A sync to coordinates is refused if it is on the other side of the meridian from where the mount points.</summary>
    internal bool NoSyncPastMeridian { get; set; }

    // Further than a sync is expected to move either axis: GSServer's usual sync limit.
    private const double NearbyDegrees = 30;

    /// <summary>Every write of an axis's position counter goes through this, so that the pointing model hears of it.</summary>
    public CounterWriter Counters { get; } = new(mount);

    /// <summary>A sync to coordinates wrote the counters: what it measured. Runs on the syncing thread, which may hold a lock.</summary>
    public Action<SyncCapture>? Captured { get; set; }

    /// <summary>
    /// Any sync wrote the counters: the mount angles as it arrived, and those they were set to. Runs on the syncing
    /// thread, which may hold a lock, and must not throw.
    /// </summary>
    public Action<AxisPosition, AxisPosition>? Applied { get; set; }

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);
    // Less than an axis moves between two reads at the sidereal rate, and more than a step or two of a stationary one.
    private const double AtRestDegrees = 0.0001;
    private readonly TimeSpan _stopTimeout = stopTimeout ?? TimeSpan.FromSeconds(5);

    /// <summary>Syncs to topocentric equatorial coordinates. Tracking must be on.</summary>
    /// <param name="target">Where the mount is told it points.</param>
    /// <param name="localSiderealHours">Local apparent sidereal time.</param>
    /// <param name="client">The target as the client sent it, for <see cref="Captured"/>; the target itself if not given.</param>
    public void ToEquatorial(EquatorialCoordinates target, double localSiderealHours, EquatorialCoordinates? client = null)
    {
        Require(target.RightAscensionHours, 0, 24, "Right ascension");
        Require(target.DeclinationDegrees, -90, 90, "Declination");
        requireUnparked("SyncToCoordinates");
        if (!isTracking()) throw new SyncRefusedException("A sync to coordinates needs tracking to be on");

        var hourAngle = SiderealTime.HourAngleHours(localSiderealHours, target.RightAscensionHours);
        if (NoSyncPastMeridian)
        {
            // East of the meridian the hour angle is negative, west of it positive: a sync across it is refused.
            var now = geometry.ToEquatorial(geometry.MountToApp(position()), localSiderealHours);
            var nowAngle = SiderealTime.HourAngleHours(localSiderealHours, now.RightAscensionHours);
            if (hourAngle < 0 != nowAngle < 0)
                throw new SyncRefusedException("The position is on the other side of the meridian from where the mount points");
        }
        var capture = Captured is null
            ? (Func<AxisPosition, SyncCapture>?)null
            : current => Capture(current, target, client ?? target, localSiderealHours);
        Apply(geometry.PrimaryFromHourAngle(hourAngle, target.DeclinationDegrees), restoreTracking: true, capture);
    }

    /// <summary>Syncs to horizontal coordinates. Tracking must be off.</summary>
    public void ToHorizontal(HorizontalCoordinates target)
    {
        Require(target.AzimuthDegrees, 0, 360, "Azimuth");
        Require(target.AltitudeDegrees, -90, 90, "Altitude");
        requireUnparked("SyncToAltAz");
        if (isTracking()) throw new SyncRefusedException("A sync to altitude and azimuth needs tracking to be off");

        Apply(geometry.PrimaryFromHorizontal(target), restoreTracking: false);
    }

    private void Apply(AxisPosition primary, bool restoreTracking, Func<AxisPosition, SyncCapture>? capture = null)
    {
        var current = position();
        // SlewTarget keeps the side the mount is on, and a sync must never take the mount's setting for a GoTo in its
        // place: the mount does not move, so the other side would put the axes' zero up to 180 degrees out.
        var target = Nearby(primary, current)
                     ?? geometry.SlewTarget(primary, current)
                     ?? throw new SyncRefusedException("The position is outside the limits of the mount");
        if (LimitDegrees is { } limit)
        {
            var from = geometry.MountToApp(current);
            var to = geometry.MountToApp(target);
            if (Apart(to.Axis1Degrees, from.Axis1Degrees) > limit || Apart(to.Axis2Degrees, from.Axis2Degrees) > limit)
                throw new SyncRefusedException($"The position is more than {limit} degrees from where the mount points");
        }

        if (restoreTracking) setTracking(false);
        StopAxes();
        // Read again: the mount may have moved while it was stopping, and this is what an undo returns to.
        var stopped = Settled(out var coasted);
        Redefine(() =>
        {
            Counters.Write(Axis.Axis1, target.Axis1Degrees, stopped.Axis1Degrees);
            try
            {
                Counters.Write(Axis.Axis2, target.Axis2Degrees, stopped.Axis2Degrees);
            }
            catch
            {
                // One axis redefined and the other not would point nowhere real.
                Counters.Write(Axis.Axis1, stopped.Axis1Degrees, target.Axis1Degrees);
                throw;
            }
        });
        if (capture is not null) Captured?.Invoke(capture(current) with { CoastArcsec = coasted * 3600 });
        Applied?.Invoke(current, target);
        if (restoreTracking) setTracking(true);
    }

    // A mount may say it has stopped while an axis is still running down, and a position read then is out of date by the
    // time the counters are written. So the axes are read until two reads agree.
    private AxisPosition Settled(out double coasted)
    {
        var first = position();
        var last = first;
        for (var waited = TimeSpan.Zero; ; waited += PollInterval)
        {
            if (!pause(PollInterval, CancellationToken.None)) throw new OperationCanceledException();
            var next = position();
            if (Apart(next.Axis1Degrees, last.Axis1Degrees) < AtRestDegrees
                && Apart(next.Axis2Degrees, last.Axis2Degrees) < AtRestDegrees)
            {
                coasted = Math.Max(Apart(next.Axis1Degrees, first.Axis1Degrees), Apart(next.Axis2Degrees, first.Axis2Degrees));
                return next;
            }
            if (waited >= _stopTimeout) throw new SlewException(SlewFailure.TimedOut, "The axes did not come to rest for the sync");
            last = next;
        }
    }

    // A sync corrects where a German mount already is. With the counterweight up, past where a slew would put it, a
    // solution close to the present one is the one meant. Otherwise, and for a larger change, the choice is a slew's.
    private AxisPosition? Nearby(AxisPosition primary, AxisPosition current)
    {
        if (!geometry.IsCounterweightUp(current)) return null;
        double Change(AxisPosition to) => Math.Max(
            Apart(to.Axis1Degrees, current.Axis1Degrees), Apart(to.Axis2Degrees, current.Axis2Degrees));
        var other = geometry.Alternate(primary);
        var nearer = Change(other) < Change(primary) ? other : primary;
        return Change(nearer) <= NearbyDegrees ? nearer : null;
    }

    private void StopAxes()
    {
        mount.Stop(Axis.Axis1, instant: false);
        mount.Stop(Axis.Axis2, instant: false);
        for (var waited = TimeSpan.Zero; ; waited += PollInterval)
        {
            if (mount.GetAxisStatus(Axis.Axis1).FullStop && mount.GetAxisStatus(Axis.Axis2).FullStop) return;
            if (waited >= _stopTimeout)
                throw new SlewException(SlewFailure.TimedOut, "The axes did not stop for the sync");
            if (!pause(PollInterval, CancellationToken.None)) throw new OperationCanceledException();
        }
    }

    private void Redefine(Action write)
    {
        if (redefine is null) write();
        else redefine(write);
    }

    // The reading taken as the sync arrived against the target, in mechanical coordinates (spec section 2).
    private SyncCapture Capture(
        AxisPosition current, EquatorialCoordinates target, EquatorialCoordinates client, double localSiderealHours)
    {
        var error = MechanicalError.Measure(geometry, current, target, localSiderealHours);
        return new SyncCapture(
            default, localSiderealHours, client, target, current, error.App, error.PierSide, error.Flipped,
            error.TargetHourAngle, error.TargetDeclination, error.DeltaHourAngle, error.DeltaDeclination);
    }

    private static double Apart(double a, double b) => Math.Abs(Angles.Normalize360(a - b + 180) - 180);

    private static void Require(double value, double minimum, double maximum, string name)
    {
        if (!(value >= minimum && value <= maximum))
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be {minimum} to {maximum}");
    }
}
