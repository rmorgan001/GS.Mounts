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

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// The watchdog's hands on a connected mount: commands go through the session like a client's, so the slot's hold
/// for sleep or shutdown applies; the emergency stop does not wait for it. Every wait is on a task of its own.
/// </summary>
public sealed class WatchdogTarget(MountSession session, ActiveMount mount, Func<string, AxisPosition?>? positions = null)
    : IWatchdogTarget
{
    // An axis moved less than this between two reads half a second apart has stopped; sidereal rate is 0.002.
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
    public bool Busy => mount.Layer.Motions.AutoHome || session.PecCapturing;

    /// <inheritdoc/>
    public bool HeldOpen => session.KeptForWatchdog;

    /// <inheritdoc/>
    public Task CloseIfUnusedAsync() => session.CloseIfUnusedAsync(mount);

    /// <inheritdoc/>
    public Task<bool> StopAxisAsync(Axis axis) => Task.Run(async () =>
    {
        // No move by command: a park, a slew or a limit has the axis, and is not the watchdog's to end.
        if (mount.Layer.MoveRate(axis) == 0) return true;
        // The first try ends the move as the client would; later ones stop the axis whatever it is doing.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                SameMount();
                session.Command(layer =>
                {
                    if (attempt == 0) layer.MoveAxis(axis, 0);
                    else layer.StopAxis(axis, instant: attempt == 2);
                });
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
            var first = Degrees(axis);
            await Task.Delay(Between).ConfigureAwait(false);
            if (mount.Layer.MoveRate(axis) == 0 && Math.Abs(Degrees(axis) - first) < StillDegrees) return true;
        }
        return false;
    });

    /// <inheritdoc/>
    public void StopAll() => mount.Layer.EmergencyStop();

    /// <inheritdoc/>
    public Task<bool> ParkAsync(string? position) => Task.Run(async () =>
    {
        // A name that is not saved any more is a failure, not a park somewhere else.
        var at = position is null
            ? (AxisPosition?)null
            : positions?.Invoke(position) ?? throw new InvalidOperationException($"{position} is not a saved park position");
        SameMount();
        var parking = session.Command(layer => at is { } place ? layer.ParkAt(place, position) : layer.Park());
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

    private double Degrees(Axis axis)
    {
        mount.State.Refresh();
        var snapshot = mount.State.Read();
        return axis == Axis.Axis1 ? snapshot.Axis1.Degrees : snapshot.Axis2.Degrees;
    }
}
