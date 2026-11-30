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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Core.Pointing;

/// <summary>Why auto-home failed.</summary>
public enum AutoHomeFailure
{
    /// <summary>A reset did not leave the sensor saying which way it lies.</summary>
    SensorResetFailed,
    /// <summary>No sensor within the search distance, or it was not found again to confirm.</summary>
    SensorNotFound,
    /// <summary>The search had to start over too often.</summary>
    TooManyRestarts
}

/// <summary>An auto-home that did not find a sensor.</summary>
public sealed class AutoHomeException(AutoHomeFailure reason, Axis axis)
    : Exception($"Auto home failed on {axis}: {reason}")
{
    /// <summary>Why.</summary>
    public AutoHomeFailure Reason { get; } = reason;

    /// <summary>The axis being searched.</summary>
    public Axis Axis { get; } = axis;
}

/// <summary>
/// Finds the home sensor of one axis (ported from GSServer AutohomeSim). The sensor says which way it lies;
/// the axis moves towards it in steps until it trips, goes there, and crosses it once more to confirm.
/// </summary>
/// <param name="mount">Axis resolution.</param>
/// <param name="sensor">Home sensors.</param>
/// <param name="position">Reads the present mount angles.</param>
/// <param name="move">Slews to mount angles and returns when there.</param>
/// <param name="advanced">Told how much further along the search is, in GSServer's steps of its progress bar.</param>
/// <param name="reset">Told of each reset of a sensor.</param>
internal sealed class AutoHomeSearch(
    IAxisActuator mount, IHomeSensor sensor, Func<AxisPosition> position, Action<AxisPosition> move,
    Action<int>? advanced = null, Action<Axis>? reset = null)
{
    private long _trip;

    /// <summary>Leaves the axis where its sensor trips.</summary>
    /// <exception cref="AutoHomeException">The sensor was not found.</exception>
    /// <exception cref="OperationCanceledException">Aborted.</exception>
    public void Run(Axis axis, int maximumDegrees, CancellationToken cancellationToken)
    {
        AutoHomeException Failed(AutoHomeFailure reason) => new(reason, axis);

        void By(double degrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var at = position();
            move(axis == Axis.Axis1
                ? at with { Axis1Degrees = at.Axis1Degrees + degrees }
                : at with { Axis2Degrees = at.Axis2Degrees + degrees });
        }

        HomeSensorState Read()
        {
            var reading = sensor.ReadHomeSensor(axis);
            if (reading.State == HomeSensorState.Tripped) _trip = reading.Steps;
            return reading.State;
        }

        // The direction of the sensor, after a reset.
        HomeSensorState Direction()
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sensor.ResetHomeSensor(axis);
                reset?.Invoke(axis);
                var state = Read();
                if (state != HomeSensorState.Tripped) return state;
                By(1);
            }
            throw Failed(AutoHomeFailure.SensorResetFailed);
        }

        static double Towards(HomeSensorState state, double degrees) =>
            state == HomeSensorState.BehindAxis ? -degrees : degrees;

        void ToTrip()
        {
            var at = position();
            var degrees = _trip * 360.0 / mount.StepsPerRevolution(axis);
            cancellationToken.ThrowIfCancellationRequested();
            move(axis == Axis.Axis1 ? at with { Axis1Degrees = degrees } : at with { Axis2Degrees = degrees });
        }

        advanced?.Invoke(5);
        By(3.3); // away, in case the axis starts on the sensor
        var searched = 3.3;
        var restarts = 0;
        HomeSensorState? afterLastStep = null;
        var direction = HomeSensorState.AheadOfAxis;
        var found = false;
        for (var i = 0; !found && i <= maximumDegrees / 5; i++)
        {
            if (searched >= maximumDegrees) throw Failed(AutoHomeFailure.SensorNotFound);
            if (restarts >= 2) throw Failed(AutoHomeFailure.TooManyRestarts);

            var state = Direction();
            if (afterLastStep is { } previous && previous != HomeSensorState.Tripped && previous != state)
            {
                // The direction changed without a trip.
                By(Towards(direction, 2.7));
                if (Read() == HomeSensorState.Tripped) found = true;
                else (i, restarts) = (0, restarts + 1);
                continue;
            }

            direction = state;
            advanced?.Invoke(1);
            By(Towards(direction, 5));
            searched += 5;
            var now = Read();
            afterLastStep = now;
            if (now == HomeSensorState.Tripped) found = true;
            else if (now != state)
            {
                By(Towards(direction, 7.5));
                afterLastStep = Read();
                if (afterLastStep == HomeSensorState.Tripped) found = true;
                else (i, restarts) = (0, restarts + 1);
            }
        }
        if (!found) throw Failed(AutoHomeFailure.SensorNotFound);
        ToTrip();
        advanced?.Invoke(5);

        // Confirm: step off, then cross the sensor again.
        By(3.7);
        direction = Direction();
        advanced?.Invoke(5);
        By(Towards(direction, 5));
        if (Read() != HomeSensorState.Tripped) throw Failed(AutoHomeFailure.SensorNotFound);
        advanced?.Invoke(5);
        By(Towards(direction, -3)); // back, to take up backlash from the same side
        advanced?.Invoke(5);
        ToTrip();
    }
}
