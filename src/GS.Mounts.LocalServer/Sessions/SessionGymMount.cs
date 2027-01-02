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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Abstractions.State;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// A slot's mount, as Gym sees it. Moves go through the session's commands, so that its hold for sleep and shutdown
/// applies to them, and only to the connection that was held for the run. Stops wait for neither.
/// </summary>
internal sealed class SessionGymMount(MountSession session, SessionServices services) : IGymMount
{
    private static readonly AxisPosition Unknown = new(double.NaN, double.NaN);

    // The mount that the run was started on.
    private volatile ActiveMount? _held;

    /// <inheritdoc/>
    public GymMountInfo? Info()
    {
        if (session.ActiveOrNull is not { } mount) return null;
        var layer = mount.Layer;
        // Before the rest: a stop that comes while this looks is then seen by the next look.
        var stops = layer.StopCount;
        var (at, stale, age, readAt) = (Unknown, true, TimeSpan.Zero, 0L);
        try
        {
            // The last position polled: the mount is asked nothing.
            var last = mount.State.Current;
            at = new(last.Axis1.Degrees, last.Axis2.Degrees);
            // Of this very position: another may be polled meanwhile.
            readAt = last.SampleTicks;
            age = services.Clock.GetElapsedTime(readAt, services.Clock.GetTimestamp());
            stale = !(age <= mount.State.StaleLimit);
        }
        catch (PositionStaleException)
        {
            // None has been polled yet.
        }
        return new GymMountInfo(mount, at, stale, layer.Slewing, layer.Tracking, layer.AtPark, layer.Fault,
            mount.Link.State == LinkState.Connected, stops, session.Clients.AnyBut(Web.MountPanel.Client),
            mount.Supply?.Low == true, Busy(mount), age,
            mount.SupplyUnread ? null : mount.Supply?.Volts, readAt);
    }

    // What else is using it, as the name of the text that says so. A step of a spiral search is a slew like another.
    private string? Busy(ActiveMount mount) =>
        mount.Layer.Motions.AutoHome ? GymBusy.AutoHome
        : session.PecCapturing || mount.PPec?.Read().Training == true ? GymBusy.Pec
        : session.DriftRunning ? GymBusy.Drift
        : mount.Snap?.Read() is { Port1.Running: true } or { Port2.Running: true } ? GymBusy.Snap
        : null;

    /// <inheritdoc/>
    public PointingOptions? InForce() => session.OptionsInForce;

    /// <inheritdoc/>
    public GymMotors Motors()
    {
        var rates = services.Settings.GetSlot(session.Slot).MoveRates;
        if (session.ActiveOrNull is not { } mount) return GymMotors.Usual with { Rates = rates };
        var motors = new GymMotors(rates, mount.Options.MaximumAxisRate);
        if (_worms is not { } known || !ReferenceEquals(known.Mount, mount))
        {
            if (mount.Layer.Slewing) return motors;
            try
            {
                var told = (mount.Driver as IMountInformation)?.ReadMountInformation();
                double? Degrees(Axis axis, double? steps) =>
                    mount.Driver is IAxisActuator driver && steps / driver.StepsPerRevolution(axis) * 360 is > 0 and < 90 and var turn ? turn : null;
                _worms = known = new(mount, Degrees(Axis.Axis1, told?.WormStepsAxis1), Degrees(Axis.Axis2, told?.WormStepsAxis2));
            }
            catch (Exception)
            {
                // It may just have gone. It is asked again the next time.
                return motors;
            }
        }
        return motors with { Worm1Degrees = known.Axis1, Worm2Degrees = known.Axis2 };
    }

    private sealed record Worms(ActiveMount Mount, double? Axis1, double? Axis2);

    private volatile Worms? _worms;

    /// <inheritdoc/>
    public GymPrint Print()
    {
        var slot = services.Settings.GetSlot(session.Slot);
        return GymSettingKinds.Print(slot, services.Sites.Resolve(slot.Site));
    }

    /// <inheritdoc/>
    public IDisposable Hold()
    {
        var mount = session.Mount;
        var hold = mount.Layer.HoldFor(Caller.Gym, MountSession.GymIsRunning);
        _held = mount;
        return hold;
    }

    /// <inheritdoc/>
    public Task MoveTo(AxisPosition target) => Command(layer => layer.MoveAxesTo(target));

    /// <inheritdoc/>
    public void MoveAt(Axis axis, double degreesPerSecond) => Command(layer =>
    {
        layer.MoveAxis(axis, degreesPerSecond);
        return true;
    });

    /// <inheritdoc/>
    public void SetTracking(bool on) => Command(layer => layer.Tracking = on);

    /// <inheritdoc/>
    public (AxisPosition Encoders, AxisPosition Counts)? ReadEncoders()
    {
        if (_held is not { Driver: IAxisEncoders encoders } mount) return null;
        if (encoders.ReadEncoderDegrees(Axis.Axis1) is not { } axis1 || encoders.ReadEncoderDegrees(Axis.Axis2) is not { } axis2)
            return null;
        var counts = mount.State.Current;
        return (new(axis1, axis2), new(counts.Axis1.Degrees, counts.Axis2.Degrees));
    }

    /// <inheritdoc/>
    public void StopNow() => session.EmergencyStop();

    /// <inheritdoc/>
    public void StopGently()
    {
        session.NoteStop();
        Command(layer =>
        {
            layer.AbortSlew();
            return layer.Tracking = false;
        });
    }

    // The name is the thread's, and is given back before anything is waited for.
    private T Command<T>(Func<PointingLayer, T> command)
    {
        using var _ = Caller.Named(Caller.Gym);
        return session.Command(layer => ReferenceEquals(layer, _held?.Layer)
            ? command(layer)
            : throw new InvalidOperationException("The mount was closed"));
    }
}
