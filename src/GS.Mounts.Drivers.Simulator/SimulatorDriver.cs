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
using System.Globalization;
using System.Text;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Drivers.Simulator;

/// <summary>The driver of the simulated mount. Like every driver it speaks only through its link.</summary>
public sealed class SimulatorDriver : IAxisMountDriver, IHomeSensor, ISnapPorts, IMountInformation,
    ISimulatedPeriodicError
{
    private static readonly ResponseSpec Reply = new("=!"u8.ToArray(), (byte)'\r', ErrorPrefix: (byte)'!');
    private static readonly TimeSpan FirstByte = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(5);

    private IMountLink? _link;
    private IMountClock? _clock;
    private long _stepsPerRevolution;
    private long _seq;
    private (long Ticks, double Axis1, double Axis2)? _previous;
    private double _periodicError;

    /// <inheritdoc />
    public MountMetadata Metadata { get; } = new("Simulator", "Simulator", "Green Swamp", null,
        ["Base_Mesh", "RA_Axis", "Dec_Axis", "Saddle_Mesh"]);

    /// <inheritdoc />
    public DriverCapabilities Capabilities { get; private set; } = new(DriverTier.Axis, new MountCapabilities());

    /// <inheritdoc />
    public AlignmentMode Alignment { get; private set; } = AlignmentMode.GermanPolar;

    /// <inheritdoc />
    public bool HasHomeSensor { get; private set; }

    /// <inheritdoc />
    public HomeSensorReading ReadHomeSensor(Axis axis)
    {
        var value = long.Parse(Ask($"homesensor|{Number(axis)}", RequestKind.Query), CultureInfo.InvariantCulture);
        return value switch
        {
            int.MaxValue => new(HomeSensorState.AheadOfAxis),
            int.MinValue => new(HomeSensorState.BehindAxis),
            _ => new(HomeSensorState.Tripped, value)
        };
    }

    /// <inheritdoc />
    public void ResetHomeSensor(Axis axis) => Ask($"homesensorreset|{Number(axis)}", RequestKind.Set);

    /// <inheritdoc />
    public void SetSnapPort(int port, bool on)
    {
        if (port is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(port), port, "Snap ports are 1 and 2");
        Ask(SnapCommand(port, on), on ? RequestKind.Set : RequestKind.Stop);
    }

    /// <inheritdoc />
    public void ReleaseSnapPorts()
    {
        foreach (var port in new[] { 1, 2 })
            Link.Submit(Request(SnapCommand(port, false), Lane.Normal, RequestKind.Stop, new RetryPolicy(2)));
    }

    private static string SnapCommand(int port, bool on) => $"snapport|{port}|{on}";

    /// <inheritdoc />
    public MountInformation ReadMountInformation()
    {
        string Read(string command) => Ask(command, RequestKind.Query);
        var turn = long.Parse(Read("getrevsteps"), CultureInfo.InvariantCulture);
        var worm = double.Parse(Read("spw"), CultureInfo.InvariantCulture);
        var features = Read("capabilities").Split('|');
        // What GSServer shows for its simulator: it has no timer, voltage or axis versions of its own.
        return new MountInformation(
            Read("mountname"), Read("mountversion"), turn, turn, worm, worm, FrequencyAxis1: 0, FrequencyAxis2: 0,
            CustomOffsetAxis1: 0, CustomOffsetAxis2: 0, Capabilities: "N/A", CanPPec: bool.Parse(features[6]),
            CanPolarLed: bool.Parse(features[5]), CanHomeSensor: bool.Parse(features[4]),
            CanAdvancedCommandSet: false, LowVoltageError: false, ControllerVoltage: 0);
    }

    /// <inheritdoc />
    public bool HasPeriodicError => _periodicError > 0;

    /// <inheritdoc />
    public double PeriodicErrorArcseconds(double wormPhase)
    {
        var theta = 2 * Math.PI * wormPhase;
        // A worm's error is mostly at its own frequency, with a little at two and three times it.
        return _periodicError * (Math.Sin(theta) + Math.Sin(2 * theta + 1.0) / 3 + Math.Sin(3 * theta - 0.5) / 8);
    }

    /// <inheritdoc />
    public object? Extension { get; init; }

    private IMountLink Link => _link ?? throw new InvalidOperationException("The driver is not attached");

    /// <inheritdoc />
    public void Attach(IMountLink link, SlotSettings settings, IMountClock clock)
    {
        _link = link;
        _clock = clock;
        var simulator = SimulatorSettings.From(settings);
        Alignment = simulator.MountType;
        _periodicError = simulator.PeriodicErrorArcseconds;
        Capabilities = Capabilities with
        {
            Mount = simulator.Capabilities,
            Speed = new AxisSpeed(simulator.MaximumRate, simulator.Acceleration)
        };
    }

    /// <inheritdoc />
    public void Initialize(CancellationToken cancellationToken)
    {
        _stepsPerRevolution = long.Parse(
            Ask("getrevsteps", RequestKind.Query, cancellationToken), CultureInfo.InvariantCulture);
        HasHomeSensor = bool.Parse(Ask("capabilities", RequestKind.Query, cancellationToken).Split('|')[4]);
    }

    /// <inheritdoc />
    public long StepsPerRevolution(Axis axis) => _stepsPerRevolution > 0
        ? _stepsPerRevolution
        : throw new InvalidOperationException("The driver is not initialised");

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> BuildPoll() =>
        // Degrees, which are exact: rounding to whole steps would add an error of up to 0.1 arcsecond.
        new[] { "degrees|1", "degrees|2", "axisstatus|1", "axisstatus|2" }
            .Select(c => Request(c, Lane.Normal, RequestKind.Poll, RetryPolicy.None)).ToArray();

    /// <inheritdoc />
    public PollResult ParsePoll(IReadOnlyList<MountResponse> responses)
    {
        if (responses.Count != 4) throw new ArgumentException("A poll has four replies", nameof(responses));
        var text = responses.Select(Value).ToArray();
        var degrees1 = double.Parse(text[0], CultureInfo.InvariantCulture);
        var degrees2 = double.Parse(text[1], CultureInfo.InvariantCulture);
        var steps1 = Steps(degrees1);
        var steps2 = Steps(degrees2);

        // The rate comes from consecutive polls.
        var now = _clock!.GetTimestamp();
        double rate1 = 0, rate2 = 0;
        if (_previous is { } last && now > last.Ticks)
        {
            var seconds = _clock.GetElapsedTime(last.Ticks, now).TotalSeconds;
            rate1 = (degrees1 - last.Axis1) / seconds;
            rate2 = (degrees2 - last.Axis2) / seconds;
        }
        _previous = (now, degrees1, degrees2);

        return new PollResult(
            new AxisSample(steps1, degrees1, rate1, Status(text[2])),
            new AxisSample(steps2, degrees2, rate2, Status(text[3])));
    }

    /// <inheritdoc />
    public void SetAxisRate(Axis axis, double degreesPerSecond) =>
        Ask($"tracking|{Number(axis)}|{Format(degreesPerSecond)}", RequestKind.Motion);

    /// <inheritdoc />
    public void MoveSteps(Axis axis, long steps)
    {
        var current = long.Parse(Ask($"steps|{Number(axis)}", RequestKind.Query), CultureInfo.InvariantCulture);
        GoToSteps(axis, current + steps);
    }

    /// <inheritdoc />
    public void GoToSteps(Axis axis, long target) =>
        Ask($"gototarget|{Number(axis)}|{Format(Degrees(target))}", RequestKind.Motion);

    /// <inheritdoc />
    public void SetAxisPosition(Axis axis, long steps) =>
        Ask($"setdegrees|{Number(axis)}|{Format(Degrees(steps))}", RequestKind.Set);

    /// <inheritdoc />
    public AxisStatus GetAxisStatus(Axis axis) => Status(Ask($"axisstatus|{Number(axis)}", RequestKind.Query));

    // Stops are submitted without waiting: they are also sent from the link's own thread and during shutdown.

    /// <inheritdoc />
    public void Stop(Axis axis, bool instant) => Link.Submit(StopRequest(axis, instant));

    /// <inheritdoc />
    public void EmergencyStopAll()
    {
        // Separate submissions, so that a failure on one axis does not abandon the other.
        Stop(Axis.Axis1, instant: true);
        Stop(Axis.Axis2, instant: true);
    }

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> PulseStart(Axis axis, double guideRateDegreesPerSecond) =>
        SubmitExpress($"pulse|{Number(axis)}|{Format(guideRateDegreesPerSecond)}");

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> PulseRestore(Axis axis, double trackingRateDegreesPerSecond) =>
        SubmitExpress($"pulse|{Number(axis)}|0", $"tracking|{Number(axis)}|{Format(trackingRateDegreesPerSecond)}");

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private IReadOnlyList<MountRequest> SubmitExpress(params string[] commands)
    {
        var requests = commands.Select(c => Request(c, Lane.Express, RequestKind.Pulse, RetryPolicy.None)).ToArray();
        Link.SubmitGroup(requests);
        return requests;
    }

    private MountRequest StopRequest(Axis axis, bool instant) =>
        Request($"stop|{Number(axis)}|{instant}", Lane.Express, RequestKind.Stop, new RetryPolicy(2));

    private MountRequest Request(string command, Lane lane, RequestKind kind, RetryPolicy retry) => new(
        Interlocked.Increment(ref _seq), lane, Encoding.ASCII.GetBytes(command + "\r"), Reply, retry,
        FirstByte, Gap, kind);

    private string Ask(string command, RequestKind kind, CancellationToken cancellationToken = default)
    {
        var retry = kind is RequestKind.Query or RequestKind.Set or RequestKind.Stop
            ? new RetryPolicy(2)
            : RetryPolicy.None;
        var request = Request(command, Lane.Normal, kind, retry);
        Link.Submit(request);
        if (!request.Done.Task.Wait((int)Answer.TotalMilliseconds, cancellationToken))
            throw new MountException($"No answer to {command}", ReplyStatus.NoReply);
        return Value(request.Done.Task.Result);
    }

    private static string Value(MountResponse response) => response.IsOk
        ? Encoding.ASCII.GetString(response.Data)
        : throw new MountException(
            $"Request {response.Seq} failed: {response.Message ?? response.Status.ToString()}", response.Status);

    private static AxisStatus Status(string text)
    {
        var parts = text.Split('|');
        return new AxisStatus(bool.Parse(parts[0]), bool.Parse(parts[1]), bool.Parse(parts[2]));
    }

    private double Degrees(long steps) => steps * 360.0 / StepsPerRevolution(Axis.Axis1);

    private long Steps(double degrees) => (long)Math.Round(degrees / 360 * StepsPerRevolution(Axis.Axis1));

    private static int Number(Axis axis) => (int)axis + 1;

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
