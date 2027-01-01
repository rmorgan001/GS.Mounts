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
using GS.Mounts.Abstractions;
using System.Runtime.InteropServices;
using System.Text;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Api.Contracts;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;
using ControlModeSetting = GS.Mounts.Abstractions.Settings.ControlMode;

namespace GS.Mounts.LocalServer.Com;

/// <summary>
/// The mount API of one slot (spec section 12). It joins the slot's clients like a telescope, and everything it
/// does goes through the same link, pointing layer and state.
/// </summary>
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public abstract class MountApiComBase : ComObjectBase, IMountApi
{
    private static readonly TimeSpan RawFirstByte = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RawGap = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RawAnswer = TimeSpan.FromSeconds(5);
    // Apart from the driver's own numbering.
    private static long _rawSequence = 1_000_000_000;

    private protected MountApiComBase(ComContext context, int slot) : base(context, slot, "Api")
    {
    }

    // Everything that does something is logged, as the telescope driver's commands are: the call before it runs, a
    // refusal as a warning. Reads are logged by the base class, while the monitor is collecting detail.
    private protected override void LogStarted(MemberKind kind, string member, string arguments)
    {
        // A raw command logs itself, with the sequence number that the traffic log carries.
        // A question about a GoTo does nothing, and a program may ask it as often as it likes.
        if (kind == MemberKind.Get || member is nameof(SendRaw) or nameof(GetGotoSide)) return;
        Write(MonitorType.Information, kind == MemberKind.Set ? "set_" + member : member,
            Text($"Api|{InstanceId}|{(arguments.Length > 0 ? arguments : "Started")}"));
    }

    private protected override void LogFailed(
        MemberKind kind, string member, string arguments, Exception translated, Exception cause, long start)
    {
        base.LogFailed(kind, member, arguments, translated, cause, start);
        if (kind == MemberKind.Get) return;
        Write(MonitorType.Warning, kind == MemberKind.Set ? "set_" + member : member,
            Text($"Api|{InstanceId}|{translated.GetType().Name}: {translated.Message}"));
    }

    private void Write(MonitorType type, string method, string message) => Context.Monitor.Log(
        MonitorDevice.Telescope, MonitorCategory.Interface, type, Slot, message, method);

    private MountSession Session => Context.Slots[Slot];

    private SlotSettings Settings => Context.Settings.GetSlot(Slot);

    private ActiveMount Mount => Session.IsConnected(InstanceId)
        ? Session.Mount
        : throw new MountNotConnectedException($"{SlotLabel.ChooserName(Slot)} is not connected");

    // ---- The slot ----------------------------------------------------------------------------------------

    int IMountApi.Slot => Get(nameof(IMountApi.Slot), () => Slot);

    public string DriverId => Get(nameof(DriverId), () => Settings.DriverId ?? "");

    public string DisplayName => Get(nameof(DisplayName), () => Settings.DisplayName);

    public string ControlMode => Get(nameof(ControlMode), () => Settings.ControlMode.ToString());

    public bool IsConnected => Get(nameof(IsConnected), () => Session.IsConnected(InstanceId));

    public void Connect() => Invoke(nameof(Connect), "", () => Session.Connect(InstanceId, CallingProgram()));

    public void Disconnect() => Invoke(nameof(Disconnect), "", () => Session.Disconnect(InstanceId));

    public IMountApiCapabilities Capabilities => Get(nameof(Capabilities), () =>
    {
        var mount = Mount;
        return (IMountApiCapabilities)new ApiCapabilities(mount.Options.Capabilities,
            (int)mount.Options.Geometry.Mode, mount.Driver is IHomeSensor { HasHomeSensor: true });
    });

    // ---- Axes --------------------------------------------------------------------------------------------

    public double GetAxisPosition(int axis) => Call(MemberKind.Method, nameof(GetAxisPosition), Text($"{axis}"),
        () => Sample(axis).Degrees);

    public int GetAxisSteps(int axis) => Call(MemberKind.Method, nameof(GetAxisSteps), Text($"{axis}"),
        () => checked((int)Sample(axis).Steps));

    private AxisSample Sample(int axis)
    {
        var which = ToAxis(axis);
        var state = Measured();
        return which == Axis.Axis1 ? state.Axis1 : state.Axis2;
    }

    // Measured now rather than projected.
    private MountSnapshot Measured()
    {
        var mount = Mount;
        mount.State.Refresh();
        return mount.State.Read();
    }

    public void AxisSlew(int axis, double degreesPerSecond) => Invoke(nameof(AxisSlew),
        Text($"{axis}, {degreesPerSecond}"),
        () =>
        {
            Move(layer => layer.MoveAxis(ToAxis(axis), degreesPerSecond));
            Session.Watchdog?.MoveStarted(InstanceId, ToAxis(axis), degreesPerSecond);
        });

    public void AxisStop(int axis) => Stop(nameof(AxisStop), axis, instant: false);

    public void AxisStopInstant(int axis) => Stop(nameof(AxisStopInstant), axis, instant: true);

    // Allowed whoever has control: stopping is always welcome.
    private void Stop(string method, int axis, bool instant) => Invoke(method, Text($"{axis}"), () =>
    {
        var which = ToAxis(axis);
        _ = Mount;
        Session.Command(layer => layer.StopAxis(which, instant));
        Session.Watchdog?.MoveEnded(which);
    });

    public void AxisMoveSteps(int axis, int steps) => Invoke(nameof(AxisMoveSteps), Text($"{axis}, {steps}"), () =>
    {
        var which = ToAxis(axis);
        var mount = Mount;
        var revolution = ((IAxisActuator)mount.Driver).StepsPerRevolution(which);
        var from = Sample(axis).Degrees;
        Move(layer => _ = layer.MoveAxisTo(which, from + steps * 360.0 / revolution));
    });

    public void AxisGoTo(int axis, double degrees) => Invoke(nameof(AxisGoTo), Text($"{axis}, {degrees}"),
        () => Move(layer => _ = layer.MoveAxisTo(ToAxis(axis), degrees)));

    public void AxisPulse(int axis, double guideRate, int milliseconds) => Invoke(nameof(AxisPulse),
        Text($"{axis}, {guideRate}, {milliseconds}"),
        () => Move(layer => layer.PulseAxis(ToAxis(axis), guideRate, milliseconds)));

    // ---- Telemetry and diagnostics -----------------------------------------------------------------------

    public IMountApiSnapshot GetSnapshot() => Call(MemberKind.Method, nameof(GetSnapshot), "",
        () => (IMountApiSnapshot)new ApiSnapshot(Mount.State.Read()));

    public IMountApiPositions GetPositionsAndTime() => Call(MemberKind.Method, nameof(GetPositionsAndTime), "",
        () => (IMountApiPositions)new ApiPositions(Measured()));

    public IMountApiGotoSide GetGotoSide(double rightAscensionHours, double declinationDegrees) =>
        Call(MemberKind.Method, nameof(GetGotoSide), Text($"RA|{rightAscensionHours}|Dec|{declinationDegrees}"),
            () =>
            {
                var mount = Mount;
                var target = new EquatorialCoordinates(rightAscensionHours, declinationDegrees);
                return (IMountApiGotoSide)new ApiGotoSide(Session.PreviewSlew(() => mount.Layer.PreviewSlew(target)),
                    mount.Options.Geometry.Mode == AlignmentMode.GermanPolar);
            });

    public IMountApiLinkStatistics GetLinkStatistics() => Call(MemberKind.Method, nameof(GetLinkStatistics), "",
        () => (IMountApiLinkStatistics)new ApiLinkStatistics(Mount.Link.Statistics));

    public string GetLastFault() => Call(MemberKind.Method, nameof(GetLastFault), "", () =>
    {
        var layer = Mount.Layer;
        return layer.Fault ?? layer.LastError?.Message ?? "";
    });

    // ---- Raw commands and the driver ---------------------------------------------------------------------

    public string SendRaw(string payload, int expectedLength, string terminator) => Call(MemberKind.Method,
        nameof(SendRaw), $"{Visible(payload)}", () =>
        {
            var mount = Mount;
            RequireWritable();
            Session.RequireNotHeld();
            // It does not go through the pointing layer, which would refuse it.
            Session.RequireNoGym();
            if (!Settings.AllowRawCommands)
                throw new InvalidOperationException($"Raw commands are not allowed on {SlotLabel.ChooserName(Slot)}");
            if (string.IsNullOrEmpty(payload)) throw new ArgumentException("There is nothing to send");
            if (terminator is not { Length: 1 } || terminator[0] > 127)
                throw new ArgumentException("The terminator must be one ASCII character");
            ArgumentOutOfRangeException.ThrowIfNegative(expectedLength);
            if ((mount.Driver as IRawCommandGuard)?.Refusal(payload) is { } refusal)
                throw new InvalidOperationException(refusal);

            var request = new MountRequest(Interlocked.Increment(ref _rawSequence), Lane.Normal,
                Encoding.ASCII.GetBytes(payload),
                new ResponseSpec([], (byte)terminator[0], expectedLength == 0 ? null : expectedLength),
                RetryPolicy.None, RawFirstByte, RawGap, RequestKind.Raw);
            // Always logged, with the sequence number that the traffic log carries.
            LogRaw($"Raw #{request.Seq} sent {Visible(payload)}");
            mount.Link.Submit(request);
            try
            {
                if (!request.Done.Task.Wait(RawAnswer))
                    throw new TimeoutException($"No answer to raw command #{request.Seq}");
                var response = request.Done.Task.Result;
                var reply = Encoding.ASCII.GetString(response.Data);
                LogRaw($"Raw #{request.Seq} {response.Status} {Visible(reply)}");
                return response.IsOk
                    ? reply
                    : throw new IOException(
                        $"Raw command #{request.Seq} failed: {response.Message ?? response.Status.ToString()}");
            }
            finally
            {
                mount.State.Refresh();
            }
        });

    public object Extension => Get(nameof(Extension), () =>
    {
        var mount = Mount;
        RequireWritable();
        Session.RequireNoGym();
        return mount.Driver.Extension!;
    });

    // ---- Rules -------------------------------------------------------------------------------------------

    private void RequireWritable()
    {
        if (Settings.ControlMode == ControlModeSetting.AscomOnly)
            throw new InvalidOperationException($"{SlotLabel.ChooserName(Slot)} is for ASCOM clients; the API is read-only");
    }

    private void Move(Action<PointingLayer> command)
    {
        _ = Mount;
        RequireWritable();
        Session.Command(command);
    }

    private static Axis ToAxis(int axis) => axis switch
    {
        1 => Axis.Axis1,
        2 => Axis.Axis2,
        _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "Axes are numbered 1 and 2")
    };

    private static string Visible(string? text) => (text ?? "").Replace("\r", "\\r").Replace("\n", "\\n");

    private void LogRaw(string message) => Context.Monitor.Log(MonitorDevice.Telescope, MonitorCategory.Interface,
        MonitorType.Information, Slot, message);
}

[ComVisible(true), Guid(ComIds.MountApi1), ProgId("GS.Mount1.MountApi")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApi))]
public sealed class MountApi1(ComContext context) : MountApiComBase(context, 1), IMountApi;

[ComVisible(true), Guid(ComIds.MountApi2), ProgId("GS.Mount2.MountApi")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApi))]
public sealed class MountApi2(ComContext context) : MountApiComBase(context, 2), IMountApi;

[ComVisible(true), Guid(ComIds.MountApi3), ProgId("GS.Mount3.MountApi")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApi))]
public sealed class MountApi3(ComContext context) : MountApiComBase(context, 3), IMountApi;

[ComVisible(true), Guid(ComIds.MountApi4), ProgId("GS.Mount4.MountApi")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApi))]
public sealed class MountApi4(ComContext context) : MountApiComBase(context, 4), IMountApi;

[ComVisible(true), Guid(ComIds.MountApi5), ProgId("GS.Mount5.MountApi")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApi))]
public sealed class MountApi5(ComContext context) : MountApiComBase(context, 5), IMountApi;

[ComVisible(true), Guid(ComIds.MountApi6), ProgId("GS.Mount6.MountApi")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IMountApi))]
public sealed class MountApi6(ComContext context) : MountApiComBase(context, 6), IMountApi;
