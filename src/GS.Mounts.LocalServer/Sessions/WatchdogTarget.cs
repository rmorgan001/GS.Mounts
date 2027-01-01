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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// The watchdog's hands on a connected mount: commands go through the session like a client's, so the slot's hold
/// for sleep or shutdown applies; the emergency stop does not wait for it. Every wait is on a task of its own.
/// </summary>
public sealed class WatchdogTarget(
    MountSession session, ActiveMount mount, Func<string, AxisPosition?>? positions = null,
    Func<MountSnapshot>? read = null) : IWatchdogTarget
{
    // An axis that between two reads half a second apart is within this of where tracking alone would have taken it
    // is no longer moving by command. Tracking is not always slow: with rate offsets, or on an altazimuth mount
    // near the zenith, the axis turns at many times the sidereal rate.
    private const double StillDegrees = 0.02;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LongestPark = TimeSpan.FromMinutes(15);

    /// <inheritdoc/>
    // The commands go through the session, which serves whatever mount it has now: not one that has closed since.
    private void SameMount()
    {
        if (!ReferenceEquals(session.ActiveOrNull, mount)) throw new InvalidOperationException("The mount was closed");
    }

    public double MoveRate(Axis axis) => mount.Layer.MoveRate(axis);

    /// <inheritdoc/>
    public bool Parked => mount.Layer.AtPark;

    /// <inheritdoc/>
    public bool Tracking => mount.Layer.Tracking;

    /// <inheritdoc/>
    public bool Moving => mount.Layer.Slewing;

    /// <inheritdoc/>
    public bool Finishing =>
        mount.Layer.Slewing && mount.Layer.MoveRate(Axis.Axis1) == 0 && mount.Layer.MoveRate(Axis.Axis2) == 0;

    /// <inheritdoc/>
    public WatchdogHold Hold =>
        mount.Layer.Motions.AutoHome ? WatchdogHold.AutoHome
        : session.GymRunning ? WatchdogHold.Gym
        : session.PecCapturing ? WatchdogHold.PecCapture
        : session.DriftPhaseNow is { } phase && Holds(phase) ? WatchdogHold.DriftAlignment
        : WatchdogHold.None;

    /// <inheritdoc/>
    public bool HasParkPosition => session.ParkPositionSaved;

    /// <summary>
    /// Whether a drift alignment in that phase is running by itself. One that waits for a person does not hold the
    /// watchdog off: the person may have gone.
    /// </summary>
    public static bool Holds(DriftPhase phase) => phase is DriftPhase.Preparing or DriftPhase.Slewing
        or DriftPhase.Acquiring or DriftPhase.Settling or DriftPhase.Measuring or DriftPhase.Reporting;

    /// <inheritdoc/>
    public bool HeldOpen => session.KeptForWatchdog;

    /// <inheritdoc/>
    public Task CloseIfUnusedAsync() => session.CloseIfUnusedAsync(mount);

    /// <inheritdoc/>
    public void Release(long client) => session.Release(client);

    /// <inheritdoc/>
    public Task<bool> StopAxisAsync(Axis axis) => Task.Run(async () =>
    {
        // No move by command: a park, a slew or a limit has the axis, and is not the watchdog's to end.
        if (mount.Layer.MoveRate(axis) == 0) return true;
        // The first try ends the move as the client would; later ones stop the axis whatever it is doing.
        var sent = false;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            // A slew, a park or a new move begun since the first stop has the axis now, and is not to be halted.
            if (sent && TakenOver(axis)) return true;
            try
            {
                SameMount();
                session.Command(layer =>
                {
                    if (attempt == 0) layer.MoveAxis(axis, 0);
                    else layer.StopAxis(axis, instant: attempt == 2);
                });
                sent = true;
            }
            catch (MountSuspendedException)
            {
                throw;
            }
            catch (InvalidOperationException) when (attempt < 2 && ReferenceEquals(session.ActiveOrNull, mount))
            {
                // Refused: the next try is a harder stop.
            }
            await Task.Delay(Between).ConfigureAwait(false);
            var first = Position();
            // The rate the axis should have now that the move is over: tracking's, or none. Read at both ends, as
            // an altazimuth mount's changes.
            var before = TrackingRate(axis);
            var began = System.Diagnostics.Stopwatch.GetTimestamp();
            await Task.Delay(Between).ConfigureAwait(false);
            if (sent && TakenOver(axis)) return true;
            if (mount.Layer.MoveRate(axis) != 0) continue;
            var second = Position();
            var moved = Degrees(second, axis) - Degrees(first, axis);
            // The time the axis had to turn in is the time between the two positions as the mount measured them.
            // This thread may be held up beside either read, and its own watch is then out by that much: at a fast
            // tracking rate, by more of the axis's travel than is allowed here.
            var seconds = session.Clock.GetElapsedTime(first.SampleTicks, second.SampleTicks).TotalSeconds;
            // The same position again, as when the mount did not answer: it has no time of its own, and the time
            // waited stands for it.
            if (seconds <= 0) seconds = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalSeconds;
            var after = TrackingRate(axis);
            var (least, most) = (Math.Min(before, after) * seconds, Math.Max(before, after) * seconds);
            if (moved > least - StillDegrees && moved < most + StillDegrees) return true;
        }
        return false;
    });

    // What tracking asks of the axis, in degrees a second; 0 when the mount is not tracking.
    private double TrackingRate(Axis axis) => mount.Layer.Tracking ? mount.Layer.DesiredRate(axis) : 0;

    // The axis has been given something else to do since the watchdog's stop.
    private bool TakenOver(Axis axis)
    {
        if (mount.Layer.MoveRate(axis) != 0) return true;
        return mount.Layer.SlewState switch
        {
            SlewState.RaDec or SlewState.AltAz or SlewState.Park or SlewState.Home or SlewState.HandPad => true,
            // With no rate on either axis it is a move of an axis to an angle, which has none. With a rate on the
            // other axis it is that axis's move, and says nothing of this one.
            SlewState.MoveAxis => mount.Layer.MoveRate(Axis.Axis1) == 0 && mount.Layer.MoveRate(Axis.Axis2) == 0,
            // None and Settling: nothing new has the axis.
            _ => false
        };
    }

    /// <inheritdoc/>
    public void StopAll() => mount.Layer.EmergencyStop();

    /// <inheritdoc/>
    public Task<bool> ParkAsync(string? position) => Task.Run(async () =>
    {
        // A name that is neither Default nor saved any more is a failure, not a park somewhere else.
        var at = position is null
            ? (AxisPosition?)null
            : positions?.Invoke(position) ?? throw new InvalidOperationException($"{position} is not a saved park position");
        SameMount();
        var parking = session.Command(layer =>
            at is { } place ? layer.ParkAt(place, position, usual: DefaultPark.Is(position)) : layer.Park());
        var done = await Task.WhenAny(parking, Task.Delay(LongestPark)).ConfigureAwait(false);
        if (done != parking) return false;
        try
        {
            await parking.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A stop and a fault end a park alike. The fault is written just after the park is cancelled: give it a moment.
            await Task.Delay(Between).ConfigureAwait(false);
            if (mount.Layer.Fault is { } fault) throw new InvalidOperationException($"The park was ended by a fault: {fault}");
            throw;
        }
        return mount.Layer.AtPark;
    });

    /// <inheritdoc/>
    public void StopTracking()
    {
        SameMount();
        session.Command(layer => layer.Tracking = false);
    }

    // Where the mount is now, by a read of it made for this. A test gives its own, to stand in the way as a busy
    // computer does.
    private MountSnapshot Position()
    {
        if (read is not null) return read();
        mount.State.Refresh();
        return mount.State.Read();
    }

    private static double Degrees(MountSnapshot snapshot, Axis axis) =>
        axis == Axis.Axis1 ? snapshot.Axis1.Degrees : snapshot.Axis2.Degrees;
}
