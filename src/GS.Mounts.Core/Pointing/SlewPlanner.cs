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

/// <summary>
/// Slews both axes: one long move, then corrections that aim where the target will be when they finish
/// (ported from GSServer's goto and precision goto). Runs on the caller's thread.
/// </summary>
/// <param name="mount">Axis motion.</param>
/// <param name="position">Reads the present mount angles.</param>
/// <param name="time">Clock.</param>
/// <param name="pause">Waits for a time; returns false if cancelled first.</param>
/// <param name="options">Tuning.</param>
public sealed class SlewPlanner(
    IAxisActuator mount, Func<AxisPosition> position, TimeProvider time,
    Func<TimeSpan, CancellationToken, bool> pause, SlewOptions options)
{
    /// <summary>
    /// Called in each slew when both axes have been found at rest, before they are sent. It must not throw.
    /// </summary>
    internal Action? AtRest { get; set; }

    /// <summary>Slews to a goal. Whatever ends a slew early also stops both axes.</summary>
    /// <param name="goal">Where to go.</param>
    /// <param name="cancellationToken">Aborts the slew.</param>
    /// <param name="started">Called once both axes have been told to move.</param>
    /// <exception cref="SlewException">The target is unreachable or the slew timed out.</exception>
    /// <exception cref="OperationCanceledException">The slew was aborted.</exception>
    public SlewResult Run(SlewGoal goal, CancellationToken cancellationToken, Action? started = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = position();
        var target = goal.At(Now(), current, first: true)
                     ?? throw new SlewException(SlewFailure.Unreachable, LimitWords.Unreachable(goal.Refused));
        try
        {
            StopBoth();
            if (!WaitForStop([true, true], options.CorrectionTimeout, cancellationToken))
                throw new SlewException(SlewFailure.TimedOut, "The axes did not stop before the slew");
            AtRest?.Invoke();
            // An axis that was turning is not sent back to an angle it has left.
            if (goal.FromRest) target = goal.At(Now(), position(), first: true) ?? target;

            GoTo(Axis.Axis1, target.Axis1Degrees);
            GoTo(Axis.Axis2, target.Axis2Degrees);
            started?.Invoke();
            if (!WaitForStop([true, true], Timeout(current, target), cancellationToken))
                throw new SlewException(SlewFailure.TimedOut, "The slew did not finish in time");

            var result = Correct(goal, cancellationToken);
            if (options.SettleTime > TimeSpan.Zero) Pause(options.SettleTime, cancellationToken);
            return result;
        }
        catch
        {
            StopAfterFailure();
            throw;
        }
    }

    private SlewResult Correct(SlewGoal goal, CancellationToken cancellationToken)
    {
        var lead = options.InitialLead;
        bool done1 = false, done2 = false;
        for (var corrections = 0; ; corrections++)
        {
            var start = time.GetTimestamp();
            var current = position();
            // Aim where the target will be when this correction finishes.
            var target = goal.At(Now() + lead, current, first: false)
                         ?? throw new SlewException(SlewFailure.Unreachable, LimitWords.Left(goal.Refused));
            var error1 = Difference(target.Axis1Degrees, current.Axis1Degrees);
            var error2 = Difference(target.Axis2Degrees, current.Axis2Degrees);
            // An axis that has arrived stays put rather than chasing a moving target.
            done1 |= Math.Abs(error1) <= Precision(Axis.Axis1);
            done2 |= Math.Abs(error2) <= Precision(Axis.Axis2);
            if ((done1 && done2) || corrections == options.MaximumCorrections)
                return new SlewResult(done1 && done2, corrections, error1, error2);

            if (!done1) GoTo(Axis.Axis1, target.Axis1Degrees + options.Axis1Overshoot * error1);
            if (!done2) GoTo(Axis.Axis2, target.Axis2Degrees + options.Axis2Overshoot * error2);
            // A correction that overruns is measured again, as in GSServer; the count bounds the total.
            if (!WaitForStop([!done1, !done2], options.CorrectionTimeout, cancellationToken)) StopBoth();
            lead = time.GetElapsedTime(start);
        }
    }

    /// <summary>Twice the expected duration plus ten seconds (spec section 15).</summary>
    private TimeSpan Timeout(AxisPosition from, AxisPosition to)
    {
        var distance = Math.Max(
            Math.Abs(to.Axis1Degrees - from.Axis1Degrees), Math.Abs(to.Axis2Degrees - from.Axis2Degrees));
        var expected = distance / options.RateDegreesPerSecond
                       + options.RateDegreesPerSecond / options.AccelerationDegreesPerSecondSquared;
        return TimeSpan.FromSeconds(expected * 2 + 10);
    }

    private bool WaitForStop(bool[] axes, TimeSpan limit, CancellationToken cancellationToken)
    {
        var start = time.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var moving = false;
            foreach (var axis in new[] { Axis.Axis1, Axis.Axis2 })
            {
                if (axes[(int)axis] && !mount.GetAxisStatus(axis).FullStop) moving = true;
            }
            if (!moving) return true;
            if (time.GetElapsedTime(start) >= limit) return false;
            Pause(options.StatusInterval, cancellationToken);
        }
    }

    private void Pause(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (!pause(delay, cancellationToken)) throw new OperationCanceledException(cancellationToken);
    }

    private void GoTo(Axis axis, double degrees) => mount.GoToSteps(
        axis, (long)Math.Round(degrees / 360 * mount.StepsPerRevolution(axis)));

    private void StopBoth()
    {
        mount.Stop(Axis.Axis1, instant: false);
        mount.Stop(Axis.Axis2, instant: false);
    }

    // Each axis is tried whatever happens to the other, and the error that ended the slew is the one kept.
    private void StopAfterFailure()
    {
        foreach (var axis in new[] { Axis.Axis1, Axis.Axis2 })
        {
            try
            {
                mount.Stop(axis, instant: false);
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceError("Stopping {0} after a failed slew: {1}", axis, e.Message);
            }
        }
    }

    // How near to its target an axis counts as arrived.
    internal double Precision(Axis axis) =>
        Math.Max(options.PrecisionDegrees, 2 * 360.0 / mount.StepsPerRevolution(axis));

    private DateTime Now() => time.GetUtcNow().UtcDateTime;

    // Mount angles are absolute, but an error of nearly a whole turn is really a small one.
    private static double Difference(double target, double actual)
    {
        var difference = (target - actual) % 360;
        return difference > 180 ? difference - 360 : difference <= -180 ? difference + 360 : difference;
    }
}
