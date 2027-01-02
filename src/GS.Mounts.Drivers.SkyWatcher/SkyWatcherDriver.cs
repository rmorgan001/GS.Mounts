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

namespace GS.Mounts.Drivers.SkyWatcher;

/// <summary>
/// The driver of a Sky-Watcher mount: its motor controllers' commands (see <c>docs/SKYWATCHER-COMMANDS.md</c>), sent through
/// the slot's link. Like every driver it holds no transport. Ported from GreenSwampAlpaca's and GSServer's Sky-Watcher
/// code, which are the reference when a controller does something the command list does not say.
/// </summary>
public sealed class SkyWatcherDriver
    : IAxisMountDriver, IHomeSensor, ISnapPorts, IMountInformation, ISupplyVoltage, IGoToPulse, IFirmwareReport, IRawCommandGuard,
        IStopSafety, IPPec, ITrackingOffset, IAxisEncoders, IUnsupportedSettings
{
    // Counter zero is 0x800000 on the wire.
    private const long Datum = 0x800000;

    private static readonly double Sidereal = 2 * Math.PI / 86164.09065;
    private static readonly double LowSpeedMargin = 128 * Sidereal;
    private static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(8);

    private readonly long[] _stepsPerRevolution = new long[2];
    private readonly long[] _timerFrequency = new long[2];
    private readonly long[] _highSpeedRatio = new long[2];
    private readonly long[] _lowSpeedGotoMargin = new long[2];
    private readonly double[] _factorRadToStep = new double[2];
    private readonly double[] _factorRadRateToInt = new double[2];
    private readonly int[] _resolution = [1, 1];
    private readonly int[] _version = new int[2];
    private readonly int[] _model = new int[2];
    private readonly string[] _versionText = ["", ""];
    private readonly string?[] _capabilityBits = [null, null];
    private readonly ControllerStatus[] _status = new ControllerStatus[2];
    // Kept once a status has said it: a dip in the supply is over long before anyone looks.
    private volatile bool _lowVoltage;
    // A status has said it since the supply was last asked.
    private volatile bool _lowVoltageSeen;
    // The supply as it was at the last asking: whether a status had said it was low, whether that report still
    // stands, and whether the controller has given a voltage at all.
    private readonly Lock _supply = new();
    private bool _lowVoltageBefore, _lowVoltageStands, _voltageGiven;
    private readonly double[] _rateDegrees = new double[2];
    // The requests of each axis's last start for a pulse, which the mount may not have taken.
    private readonly MountRequest[]?[] _pulseStarts = new MountRequest[]?[2];

    // Stops asked of each axis, and how many there had been when it was last started. While they differ the axis may
    // be at rest or slowing whatever its last status said, and a new period alone would not start it.
    private readonly int[] _stopsAsked = new int[2];
    private readonly int[] _stopsAtStart = new int[2];

    private bool _pPecOn;
    private volatile bool _pPecTraining;
    // Alternate pPEC has turned the correction off for a pulse and the mount has not yet taken it back on.
    private volatile bool _pPecSuspended;
    private IMountLink? _link;
    private IMountClock? _clock;
    private SkyWatcherSettings _settings = new();
    private TimeSpan _firstByte = TimeSpan.FromMilliseconds(500);
    private long _seq;
    private (long Ticks, double Axis1, double Axis2, long? Micro)? _previous;
    private readonly object _clockGate = new();
    private (long Micro, long SendStart, long Complete)? _lastRead;
    private int _clockBackwards;
    private int _windowMisses;
    // The position reads of the last polls, by which a reply is matched to its request. More than one: the state service
    // polls while a sync or a command asks for a fresh read, and their replies may be handled in either order.
    private readonly Queue<MountRequest> _pollRequests = new();
    private const int PollsKept = 16;
    private const double ClockSlackMicroseconds = 20_000;
    private const double ClockSlackFraction = 0.001;
    private const int ClockRestartReads = 3;

    // X0F and a mask of what else to capture: both positions and the clock in one reply.
    private const string PositionsAndTime = "0F00000000";

    // The furthest two readings of an axis that is to be moved from them may lie apart.
    private const double ReadingsAgreeWithin = 0.1; // degrees

    // How many polls in a row the mount must refuse, or answer out of shape, before the poll asks another way.
    private const int PollStrikes = 3;

    // How the poll asks for positions on a mount run on the advanced set.
    private enum PollReads { Both, EachAxis, Older }

    private readonly Lock _pollGate = new();
    private PollReads _pollReads;
    private int _pollStrikes;
    private MountRequest? _lastPoll;
    private volatile bool _bothAxesRefused;
    private volatile bool _fullCurrentRefused;

    /// <summary>What an axis's status reply (<c>:f</c>) says, read as the command list gives it.</summary>
    private readonly record struct ControllerStatus(bool Running, bool Goto, bool Backward, bool HighSpeed, bool Initialised)
    {
        public bool Forward => !Backward;
    }

    /// <inheritdoc />
    public MountMetadata Metadata { get; } = new("SkyWatcher", "Sky-Watcher", "Sky-Watcher", null,
        ["Base_Mesh", "RA_Axis", "Dec_Axis", "Saddle_Mesh"]);

    /// <inheritdoc />
    public DriverCapabilities Capabilities { get; private set; } =
        new(DriverTier.Axis, new MountCapabilities()) { NorthernDeclinationMirrored = true };

    /// <inheritdoc />
    public AlignmentMode Alignment { get; private set; } = AlignmentMode.GermanPolar;

    /// <inheritdoc />
    // Anywhere in the text, as one send may carry several commands.
    public string? Refusal(string payload) => payload.Contains(":Q", StringComparison.Ordinal)
        ? "The bootloader command, :Q, is never sent"
        : null;

    /// <inheritdoc />
    public object? Extension { get; }

    /// <summary>Creates a driver whose <see cref="Extension"/> is its own API.</summary>
    public SkyWatcherDriver() => Extension = new SkyWatcherApi(this);

    /// <summary>The firmware version of an axis, such as 3.39; empty before the driver is initialised.</summary>
    public string FirmwareVersion(Axis axis) => _versionText[Index(axis)];

    /// <inheritdoc />
    public MountFirmware? Firmware =>
        _versionText[1].Length == 0 ? null : new MountFirmware(_versionText[1], SupportsAdvancedCommandSet);

    /// <summary>The firmware supports the advanced command set (:X commands, 32-bit counts).</summary>
    public bool SupportsAdvancedCommandSet { get; private set; }

    /// <summary>
    /// The advanced commands are in use: the firmware has them, the settings allow them and the mount answered the
    /// read of both axes when it was connected.
    /// </summary>
    public bool AdvancedInUse => SupportsAdvancedCommandSet && _settings.AdvancedCommandSet && !_bothAxesRefused;

    /// <inheritdoc />
    public bool HasHomeSensor { get; private set; }

    /// <summary>The mount has pPEC, periodic error correction trained and kept in the controller.</summary>
    public bool CanPPec => Capable(1, 0x2);

    /// <summary>The mount has an encoder on each axis.</summary>
    public bool CanDualEncoders => Capable(1, 0x1);

    /// <summary>
    /// The mount can run low-speed motion at full current. An EQ6 gives the bit, which is that it tracks at half
    /// current, and answers the command with "unknown command" all the same.
    /// </summary>
    public bool CanFullCurrent => Capable(2, 0x4) && !_fullCurrentRefused;

    /// <inheritdoc />
    public IReadOnlyList<string> UnsupportedSettings =>
        _capabilityBits[0] is null || CanFullCurrent ? [] : ["fullCurrent"];

    /// <summary>The mount has a polar-scope LED.</summary>
    public bool CanPolarLed => Capable(2, 0x1);

    /// <summary>The mount has Wi-Fi of its own.</summary>
    public bool HasWifi => Capable(2, 0x8);

    /// <summary>pPEC is on.</summary>
    public bool PPecOn => _pPecOn;

    /// <inheritdoc />
    public bool PPecTraining => _pPecTraining;

    /// <inheritdoc />
    public Action? ClientSwitchingOn { get; set; }

    // A digit of the capabilities (:qx010000): A, B, C, D, E, F, the bits as the command list gives them.
    private bool Capable(int digit, int mask) =>
        _capabilityBits[0] is { } bits && bits.Length > digit && (HexDigit(bits[digit]) & mask) != 0;

    private IMountLink Link => _link ?? throw new InvalidOperationException("The driver is not attached");

    /// <inheritdoc />
    public void Attach(IMountLink link, SlotSettings settings, IMountClock clock)
    {
        _link = link;
        _clock = clock;
        _settings = SkyWatcherSettings.From(settings);
        _firstByte = TimeSpan.FromMilliseconds(Math.Clamp(_settings.ReplyTimeoutMilliseconds, 50, 5000));
        Alignment = _settings.MountType;
        Capabilities = Capabilities with { Speed = new AxisSpeed(3.4, 2) };
    }

    /// <inheritdoc />
    public void Initialize(CancellationToken cancellationToken)
    {
        _lowVoltage = false;
        _lowVoltageSeen = false;
        lock (_supply) (_lowVoltageBefore, _lowVoltageStands, _voltageGiven) = (false, false, false);
        _bothAxesRefused = _fullCurrentRefused = false;
        ResetPollReads();
        foreach (var axis in Axes) ReadVersion(axis, cancellationToken);
        if (AdvancedInUse) ProbeBothAxes(cancellationToken);
        foreach (var axis in Axes)
        {
            ReadStepsPerRevolution(axis, cancellationToken);
            _timerFrequency[Index(axis)] = Number(Ask(axis, 'b', ct: cancellationToken));
            _highSpeedRatio[Index(axis)] = Number(Ask(axis, 'g', ct: cancellationToken));
            var i = Index(axis);
            _factorRadToStep[i] = _stepsPerRevolution[i] / (2 * Math.PI);
            _factorRadRateToInt[i] = _timerFrequency[i] / _factorRadToStep[i];
            // The shortest goto that is run at high speed: five seconds at 128 times sidereal.
            _lowSpeedGotoMargin[i] = (long)(640 * Sidereal * _factorRadToStep[i]);
        }
        foreach (var axis in Axes)
        {
            _status[Index(axis)] = ReadStatus(axis, cancellationToken);
            // An axis that has not been energised is started; one already running is left alone.
            if (!_status[Index(axis)].Initialised)
            {
                if (AdvancedInUse) AskX(axis, "0505", RequestKind.Set, cancellationToken);
                else Ask(axis, 'F', kind: RequestKind.Set, ct: cancellationToken);
            }
            _capabilityBits[Index(axis)] = ReadCapabilityBits(axis, cancellationToken);
        }
        // The controller keeps pPEC on from whoever turned it on: digit A, bit 1.
        _pPecOn = CanPPec && Capable(0, 0x2);
        // Digit A, bit 0: a training goes on in the controller, whoever is connected.
        _pPecTraining = CanPPec && Capable(0, 0x1);
        ApplyOptions(cancellationToken);
        HasHomeSensor = Axes.All(a => _capabilityBits[Index(a)] is { Length: >= 2 } bits && (HexDigit(bits[1]) & 4) != 0);
    }

    // What the owner has asked for, where the mount can: a mount without it is left alone, not refused.
    private void ApplyOptions(CancellationToken ct)
    {
        if (CanPPec && _settings.PPec) SetPPec(true);
        foreach (var axis in Axes)
        {
            if (CanDualEncoders && _settings.Encoders) SetEncoders(axis, true);
            if (CanFullCurrent && _settings.FullCurrent) SetFullCurrent(axis, true);
        }
        // The ST-4 port's speed (:P on axis 1) is for the mount, whichever axis the port moves.
        if (_settings.St4Digit is { } st4) Ask(Axis.Axis1, 'P', st4.ToString(CultureInfo.InvariantCulture), RequestKind.Set, ct);
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>Turns pPEC on or off (<c>:W</c> 2 and 3), when the mount has it. On axis 1, which turns the worm.</summary>
    public void SetPPec(bool on)
    {
        if (!CanPPec) return;
        Ask(Axis.Axis1, 'W', SkyWatcherProtocol.Hex24(on ? 2 : 3), RequestKind.Set);
        _pPecOn = on;
        _pPecSuspended = false;
    }

    /// <summary>Starts or stops training pPEC (<c>:W</c> 0 and 1), when the mount has it.</summary>
    public void SetPPecTraining(bool on)
    {
        if (!CanPPec) return;
        Ask(Axis.Axis1, 'W', SkyWatcherProtocol.Hex24(on ? 0 : 1), RequestKind.Set);
        _pPecTraining = on;
    }

    /// <inheritdoc />
    public bool ReadPPecTraining()
    {
        // A mount that does not answer is taken to be as it was.
        if (CanPPec && ReadCapabilityBits(Axis.Axis1, CancellationToken.None) is { Length: > 0 } bits)
            _pPecTraining = (HexDigit(bits[0]) & 0x1) != 0;
        return _pPecTraining;
    }

    /// <summary>Turns an axis's encoder on or off (<c>:W</c> 4 and 5), when the mount has them.</summary>
    public void SetEncoders(Axis axis, bool on)
    {
        if (CanDualEncoders) Ask(axis, 'W', SkyWatcherProtocol.Hex24(on ? 4 : 5), RequestKind.Set);
    }

    /// <summary>Full current at low speed (<c>:W</c> 6), when the mount can.</summary>
    public void SetFullCurrent(Axis axis, bool on)
    {
        if (!CanFullCurrent) return;
        var request = Request(axis, 'W', on ? "060100" : SkyWatcherProtocol.Hex24(6), Lane.Normal, RequestKind.Set, new RetryPolicy(2));
        var response = Answered(request, 'W', axis);
        // Throws for anything but an unknown command, which is no fault: the mount is left as it is.
        Value(response, 'W');
        _fullCurrentRefused = !response.IsOk;
    }

    /// <summary>The polar-scope LED's brightness, 0 to 255 (<c>:V</c>), when the mount has one.</summary>
    public void SetPolarLedLevel(int level)
    {
        if (level is < 0 or > 255) throw new ArgumentOutOfRangeException(nameof(level), level, "0 to 255");
        if (CanPolarLed) Ask(Axis.Axis1, 'V', level.ToString("X2", CultureInfo.InvariantCulture), RequestKind.Set);
    }

    /// <summary>An axis's encoder count (<c>:d</c>).</summary>
    public long ReadEncoderCount(Axis axis) => Number(Ask(axis, 'd'));

    /// <inheritdoc />
    /// <remarks>
    /// The count is taken to be in the steps of the position, as the controllers take one for the other when the
    /// encoders are on. Not yet checked on a mount that has them: docs/SKYWATCHER-REAL-MOUNT-TESTS.md, test 20.
    /// </remarks>
    public double? ReadEncoderDegrees(Axis axis) =>
        CanDualEncoders ? ReadEncoderCount(axis) * 360.0 / StepsPerRevolution(axis) : null;

    /// <inheritdoc />
    public bool PulsesByGoTo(Axis axis) => _settings.GoToDecPulse && axis == Axis.Axis2;

    /// <inheritdoc />
    public Func<CancellationToken, double> StartPulseGoTo(Axis axis, double guideRateDegreesPerSecond, int milliseconds)
    {
        var steps = (long)(guideRateDegreesPerSecond * milliseconds / 1000.0 / 360.0 * StepsPerRevolution(axis));
        if (steps == 0) return _ => 0;
        long origin;
        try
        {
            if (AdvancedInUse)
            {
                origin = ReadSteps(axis);
                AdvancedGoTo(axis, origin + steps, origin);
            }
            else
            {
                // Measured from rest: an axis that was tracking moves until it has stopped.
                StopAndWait(axis, onlyIfRunning: true);
                origin = ReadSteps(axis);
                MoveSteps(axis, steps);
            }
        }
        catch (MountException)
        {
            // The mount may have taken a command whose reply was lost: what the axis is doing is to be read again.
            Interlocked.Increment(ref _stopsAsked[Index(axis)]);
            throw;
        }
        var began = _clock!.GetTimestamp();
        // Twice the time the travel takes at the fastest low-speed rate, and the time any goto may need to start and end.
        var limit = TimeSpan.FromSeconds(3.5 + 2 * Math.Abs(Degrees(axis, steps)) / (LowSpeedMargin * 180 / Math.PI));
        return cancellationToken =>
        {
            // The goto stops itself.
            while (ReadStatus(axis, cancellationToken).Running)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Since(began) > limit)
                {
                    Stop(axis, instant: false);
                    throw new MountException($"The goto pulse on {axis} did not arrive", ReplyStatus.NoReply);
                }
                Thread.Sleep(10);
            }
            return Math.Abs(Degrees(axis, ReadSteps(axis) - origin) / guideRateDegreesPerSecond) * 1000;
        };
    }

    /// <inheritdoc />
    // As GSServer's CalcCustomTrackingOffset: with custom steps, the sidereal register value plus the offset gives a rate,
    // and the sidereal rate less that rate is added to the tracking rate. Only right ascension is used there.
    public double TrackingOffsetDegreesPerSecond(Axis axis)
    {
        if (axis != Axis.Axis1 || _settings.CustomStepsAxis1 <= 0 || _settings.CustomRaTrackingOffset == 0
            || _timerFrequency[0] <= 0) return 0;
        const double siderealArcsecondsPerSecond = 15.0410671787;
        var ratio = (double)_timerFrequency[0] / _stepsPerRevolution[0] * 1296000.0;
        var register = ratio / siderealArcsecondsPerSecond + _settings.CustomRaTrackingOffset;
        // An offset that takes the register to nothing or below has no rate to give.
        if (register <= 0) return 0;
        var offset = (siderealArcsecondsPerSecond - ratio / register) / 3600;
        return double.IsFinite(offset) ? offset : 0;
    }

    /// <inheritdoc />

    public long StepsPerRevolution(Axis axis) => _stepsPerRevolution[Index(axis)] > 0
        ? _stepsPerRevolution[Index(axis)]
        : throw new InvalidOperationException("The driver is not initialised");

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> BuildPoll()
    {
        if (!AdvancedInUse) return OlderPoll();
        lock (_pollGate)
        {
            JudgeLastPoll();
            if (_pollReads == PollReads.Older) return OlderPoll();
            MountRequest[] poll = _pollReads == PollReads.Both
                ?
                [
                    // One command reads both positions and the controller's clock (X0F).
                    PollRequest(Axis.Axis1, 'X', PositionsAndTime),
                    PollRequest(Axis.Axis1, 'X', "0001"),
                    PollRequest(Axis.Axis2, 'X', "0001")
                ]
                :
                [
                    PollRequest(Axis.Axis1, 'X', "0003"),
                    PollRequest(Axis.Axis2, 'X', "0003"),
                    PollRequest(Axis.Axis1, 'X', "0001"),
                    PollRequest(Axis.Axis2, 'X', "0001")
                ];
            _lastPoll = poll[0];
            _pollRequests.Enqueue(poll[0]);
            if (_pollRequests.Count > PollsKept) _pollRequests.Dequeue();
            return poll;
        }
    }

    /// <inheritdoc />
    public bool PositionsArePaired(IReadOnlyList<MountRequest> poll) => poll[0].Payload[1] == (byte)'j';

    private MountRequest[] OlderPoll() =>
    [
        PollRequest(Axis.Axis1, 'j', null),
        PollRequest(Axis.Axis2, 'j', null),
        PollRequest(Axis.Axis1, 'f', null),
        PollRequest(Axis.Axis2, 'f', null)
    ];

    private MountRequest PollRequest(Axis axis, char command, string? data) =>
        Request(axis, command, data, Lane.Normal, RequestKind.Poll, RetryPolicy.None);

    // A mount that keeps refusing the way it is asked for positions is asked an older way. Silence says nothing about
    // the command, and is left to the link. Called with _pollGate held.
    private void JudgeLastPoll()
    {
        if (_lastPoll?.Done.Task is not { IsCompleted: true } done) return;
        _lastPoll = null;
        switch (done.Result.Status)
        {
            case ReplyStatus.Ok:
                _pollStrikes = 0;
                break;
            case ReplyStatus.DeviceError or ReplyStatus.BadLength or ReplyStatus.BadChars:
                if (++_pollStrikes < PollStrikes) break;
                _pollStrikes = 0;
                _pollReads++;
                System.Diagnostics.Trace.TraceWarning("The mount keeps refusing the position read; now reading {0}",
                    _pollReads == PollReads.EachAxis ? "each axis by itself" : "with the older commands");
                break;
        }
    }

    // A controller's clock only goes forward, and by as much as time passes on the host between two reads. So a read
    // that carries the same time as the last, or an earlier one, is an old reply taken for a new one; and one whose
    // time has moved by more or less than the host's own time allows is a reply to another request. Either is refused,
    // and the last good read stays the one that times the next. A clock that goes back three reads running is a
    // controller that restarted, and one that misses the window three reads running is taken as a new start; both are
    // followed from there. Every reply to the read of both axes is held to this, the poll's and those before a move or
    // a pulse alike.
    private void CheckClockMoved(long micro, MountRequest? request)
    {
        lock (_clockGate)
        {
            if (_lastRead is not { } last)
            {
                Accept(micro, request);
                return;
            }
            // A reply that was complete before the last accepted one was only handled after it, by another thread: it
            // is older than the baseline and says nothing about it.
            if (request is { CompleteTicks: > 0 } older && older.CompleteTicks < last.Complete) return;
            if (micro > last.Micro)
            {
                if (request is { SendStartTicks: > 0, CompleteTicks: > 0 } sent && !FitsHostTime(micro - last.Micro, last, sent)
                    && ++_windowMisses < ClockRestartReads)
                    throw new MountException(
                        $"The controller's clock moved {micro - last.Micro} microseconds, which does not fit the time that passed " +
                        "(the window): a reply to another request",
                        ReplyStatus.BadChars);
                if (_windowMisses >= ClockRestartReads)
                {
                    _previous = null;
                    System.Diagnostics.Trace.TraceWarning(
                        "The controller's clock keeps missing the host's time window; taken as a new start at {0}", micro);
                }
                Accept(micro, request);
                return;
            }
            if (micro < last.Micro && ++_clockBackwards >= ClockRestartReads)
            {
                _previous = null;
                System.Diagnostics.Trace.TraceWarning(
                    "The controller's clock went back from {0} to {1}; taken as a restart", last.Micro, micro);
                Accept(micro, request);
                return;
            }
            throw new MountException(
                $"The controller's clock has not moved forward ({micro} after {last.Micro} microseconds): an old position reply",
                ReplyStatus.BadChars);
        }
    }

    // Called with _clockGate held.
    private void Accept(long micro, MountRequest? request)
    {
        _lastRead = (micro, request?.SendStartTicks ?? 0, request?.CompleteTicks ?? 0);
        (_clockBackwards, _windowMisses) = (0, 0);
    }

    // The controller measured this reply's position after the request began to be sent and before it was answered, and
    // the last one's likewise, so the clock moved no less than from the last answer to this send, and no more than from
    // the last send to this answer, give or take the time the clocks could differ by.
    private bool FitsHostTime(long micro, (long Micro, long SendStart, long Complete) last, MountRequest request)
    {
        if (last.Complete <= 0 || last.SendStart <= 0) return true;
        var perMicro = _clock!.TimestampFrequency / 1e6;
        var least = Math.Max(0, (request.SendStartTicks - last.Complete) / perMicro);
        var most = Math.Max(0, (request.CompleteTicks - last.SendStart) / perMicro);
        var slack = ClockSlackMicroseconds + most * ClockSlackFraction;
        return micro >= least - slack && micro <= most + slack;
    }

    private void ResetPollReads()
    {
        lock (_clockGate) (_previous, _lastRead, _clockBackwards, _windowMisses) = (null, null, 0, 0);
        lock (_pollGate) (_pollReads, _pollStrikes, _lastPoll) = (PollReads.Both, 0, null);
    }

    /// <inheritdoc />
    public PollResult ParsePoll(IReadOnlyList<MountResponse> responses)
    {
        // The replies say which way they were asked for: three are the read of both axes, four are one axis each, with
        // eight digits of position in the advanced set and six in the older.
        var advanced = AdvancedInUse;
        var both3 = responses.Count == 3;
        if (!(both3 ? advanced : responses.Count == 4))
            throw new ArgumentException("A poll has three or four replies", nameof(responses));
        long steps1, steps2;
        long? mountMicroseconds = null;
        if (both3)
        {
            // Eight digits of axis 1, eight of axis 2, sixteen of the controller's clock in microseconds.
            var both = Value(responses[0], 'X');
            if (both.Length != 32) throw new FormatException($"The positions reply is 32 digits: '{both}'");
            steps1 = Signed32(both[..8]) / _resolution[0];
            steps2 = Signed32(both[8..16]) / _resolution[1];
            mountMicroseconds = long.Parse(both[16..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            MountRequest? asked;
            lock (_pollGate) asked = _pollRequests.FirstOrDefault(r => r.Seq == responses[0].Seq);
            CheckClockMoved(mountMicroseconds.Value, asked);
            _status[0] = ParseAdvancedStatus(Value(responses[1], 'X'), _status[0]);
            _status[1] = ParseAdvancedStatus(Value(responses[2], 'X'), _status[1]);
        }
        else if (advanced && responses[0].Data.Length == 8)
        {
            steps1 = Signed32(Value(responses[0], 'X')) / _resolution[0];
            steps2 = Signed32(Value(responses[1], 'X')) / _resolution[1];
            _status[0] = ParseAdvancedStatus(Value(responses[2], 'X'), _status[0]);
            _status[1] = ParseAdvancedStatus(Value(responses[3], 'X'), _status[1]);
        }
        else
        {
            steps1 = Number(Value(responses[0], 'j')) - Datum;
            steps2 = Number(Value(responses[1], 'j')) - Datum;
            _status[0] = ParseStatus(Value(responses[2], 'f'));
            _status[1] = ParseStatus(Value(responses[3], 'f'));
        }
        var degrees1 = Degrees(Axis.Axis1, steps1);
        var degrees2 = Degrees(Axis.Axis2, steps2);

        // The rate comes from consecutive polls.
        var now = _clock!.GetTimestamp();
        double rate1 = 0, rate2 = 0;
        if (_previous is { } last && now > last.Ticks)
        {
            var seconds = _clock.GetElapsedTime(last.Ticks, now).TotalSeconds;
            // The controller's own clock times both positions exactly, which the wire does not.
            if (mountMicroseconds is { } micro && last.Micro is { } before && micro > before)
                seconds = (micro - before) / 1e6;
            rate1 = (degrees1 - last.Axis1) / seconds;
            rate2 = (degrees2 - last.Axis2) / seconds;
        }
        _previous = (now, degrees1, degrees2, mountMicroseconds);

        return new PollResult(
            new AxisSample(steps1, degrees1, rate1, ToAxisStatus(_status[0])),
            new AxisSample(steps2, degrees2, rate2, ToAxisStatus(_status[1])));
    }

    /// <inheritdoc />
    public void SetAxisRate(Axis axis, double degreesPerSecond)
    {
        var i = Index(axis);
        _rateDegrees[i] = degreesPerSecond;
        var rate = degreesPerSecond * Math.PI / 180;
        var speed = Math.Min(Math.Abs(rate), 500);
        var forward = rate > 0;

        // Too slow to turn the motor: stop it.
        if (speed <= Sidereal / 1000)
        {
            StopAndWait(axis);
            return;
        }

        if (axis == Axis.Axis1 && _pPecOn && _pPecSuspended)
        {
            Ask(axis, 'W', SkyWatcherProtocol.Hex24(2), RequestKind.Set);
            _pPecSuspended = false;
        }

        if (AdvancedInUse)
        {
            // Signed, in the controller's own (finer) counts a 1024th of a second.
            Ask(axis, 'X', "02" + RateField(axis, rate), RequestKind.Motion);
            _status[i] = _status[i] with { Running = true, Goto = false, Backward = !forward, HighSpeed = false };
            return;
        }

        var high = false;
        if (speed > LowSpeedMargin)
        {
            speed /= _highSpeedRatio[i];
            high = true;
        }
        var period = StepPeriod(axis, speed);

        var asked = Volatile.Read(ref _stopsAsked[i]);
        var status = ReadStatus(axis);
        // A new rate in the same direction and speed range is a new :I alone; the axis is not stopped.
        if (!StopPending(i) && status.Running && !status.Goto && status.HighSpeed == high && !high && status.Forward == forward)
        {
            Ask(axis, 'I', SkyWatcherProtocol.Hex24(period), RequestKind.Set);
            return;
        }
        if (status.Running) StopAndWait(axis);
        Ask(axis, 'G', Mode(high ? 3 : 1, forward ? 0 : 1), RequestKind.Set);
        Ask(axis, 'I', SkyWatcherProtocol.Hex24(period), RequestKind.Set);
        Begin(axis);
        _stopsAtStart[i] = asked;
        _pulseStarts[i] = null;
        _status[i] = status with { Running = true, Goto = false, Backward = !forward, HighSpeed = high };
    }

    /// <inheritdoc />
    public void MoveSteps(Axis axis, long steps)
    {
        if (steps == 0) return;
        _rateDegrees[Index(axis)] = 0;
        if (AdvancedInUse)
        {
            var from = ReadSteps(axis);
            AdvancedGoTo(axis, from + steps, from);
            return;
        }
        StopAndWait(axis, onlyIfRunning: true);
        Ask(axis, 'G', Mode(2, steps > 0 ? 0 : 1), RequestKind.Set);
        Ask(axis, 'H', SkyWatcherProtocol.Hex24(Math.Abs(steps)), RequestKind.Set);
        Ask(axis, 'M', SkyWatcherProtocol.Hex24(0), RequestKind.Set);
        Begin(axis);
        _status[Index(axis)] = _status[Index(axis)] with { Running = true, Goto = true, Backward = steps < 0, HighSpeed = false };
    }

    /// <inheritdoc />
    public void GoToSteps(Axis axis, long target)
    {
        _rateDegrees[Index(axis)] = 0;
        if (AdvancedInUse)
        {
            var from = ReadSteps(axis);
            if (target != from) AdvancedGoTo(axis, target, from);
            return;
        }
        // The distance is worked out from where the axis rests, read twice: the older replies do not say which axis
        // they are for, and a wrong one would be a wrong target.
        var i = Index(axis);
        StopAndWait(axis, onlyIfRunning: true);
        var steps = target - ReadTwice(axis, () => ReadSteps(axis));
        if (steps == 0) return;
        var distance = Math.Abs(steps);
        // A long goto runs at high speed, a short one at low speed.
        var high = distance > _lowSpeedGotoMargin[i];
        Ask(axis, 'G', Mode(high ? 0 : 2, steps > 0 ? 0 : 1), RequestKind.Set);
        Ask(axis, 'H', SkyWatcherProtocol.Hex24(distance), RequestKind.Set);
        Ask(axis, 'M', SkyWatcherProtocol.Hex24(_settings.BreakSteps), RequestKind.Set);
        Begin(axis);
        _status[i] = _status[i] with { Running = true, Goto = true, Backward = steps < 0, HighSpeed = high };
    }

    /// <inheritdoc />
    public void SetAxisPosition(Axis axis, long steps)
    {
        if (AdvancedInUse) AskX(axis, "01" + Field32(steps * _resolution[Index(axis)]), RequestKind.Set);
        else Ask(axis, 'E', SkyWatcherProtocol.Hex24(steps + Datum), RequestKind.Set);
    }

    /// <inheritdoc />
    public AxisStatus GetAxisStatus(Axis axis) => ToAxisStatus(ReadStatus(axis));

    // ---- Being sure of the mount over a failing line ------------------------------------------------------

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> BuildRestCheck() => [.. Axes.Select(StatusQuestion)];

    /// <inheritdoc />
    public bool IsAtRest(IReadOnlyList<MountResponse> responses) => responses.All(r => !StatusIn(r).Running);

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> BuildMountCheck()
    {
        // The line has been reopened, perhaps to another mount: the positions are asked for the usual way again.
        ResetPollReads();
        return
        [
            .. Axes.Select(StatusQuestion),
            .. AdvancedInUse
                ? new[] { Question(Axis.Axis1, 'X', PositionsAndTime) }
                : [Question(Axis.Axis1, 'j', null), Question(Axis.Axis2, 'j', null)]
        ];
    }

    /// <inheritdoc />
    public string? MountLost(IReadOnlyList<MountResponse> responses)
    {
        const string reconnect = "; connect it again";
        if (responses.Take(2).Any(r => !StatusIn(r).Initialised))
            return "The mount lost power: an axis is no longer energised" + reconnect;
        var positions = AdvancedInUse
            ? BothAxes(Value(responses[2], 'X'))
            : [Number(Value(responses[2], 'j')) - Datum, Number(Value(responses[3], 'j')) - Datum];
        // Counters at zero are those of a mount just switched on. An altazimuth mount may rest there honestly.
        return Alignment != AlignmentMode.AltAz && positions.All(p => p == 0)
            ? "The mount lost power: both position counters read zero" + reconnect
            : null;
    }

    private MountRequest StatusQuestion(Axis axis) =>
        AdvancedInUse ? Question(axis, 'X', "0001") : Question(axis, 'f', null);

    private MountRequest Question(Axis axis, char command, string? data) =>
        Request(axis, command, data, Lane.Express, RequestKind.Query, new RetryPolicy(2));

    private ControllerStatus StatusIn(MountResponse response) => AdvancedInUse
        ? ParseAdvancedStatus(Value(response, 'X'), default)
        : ParseStatus(Value(response, 'f'));

    // Stops are submitted without waiting: they are also sent from the link's own thread and during shutdown.

    /// <inheritdoc />
    public void Stop(Axis axis, bool instant)
    {
        // A later pulse is added to nothing, not to the rate the axis had.
        _rateDegrees[Index(axis)] = 0;
        Link.Submit(StopRequest(axis, instant));
        // The pulse that turned the correction off may be ending here, with no restore to turn it on.
        if (axis == Axis.Axis1 && _pPecOn && _pPecSuspended) Link.Submit(PPecResume(RequestKind.Set, new RetryPolicy(2)));
    }

    /// <inheritdoc />
    public void EmergencyStopAll()
    {
        // Separate submissions, so that a failure on one axis does not abandon the other. Nothing goes between them:
        // pPEC that a pulse left off comes back with the axis's next rate.
        Array.Clear(_rateDegrees);
        foreach (var axis in Axes) Link.Submit(StopRequest(axis, instant: true));
    }

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> PulseStart(Axis axis, double guideRateDegreesPerSecond)
    {
        var rate = RateRequests(axis, _rateDegrees[Index(axis)] + guideRateDegreesPerSecond, out _);
        return SubmitExpress([.. rate, .. AlternatePPec(axis, on: false)]);
    }

    /// <inheritdoc />
    public IReadOnlyList<MountRequest> PulseRestore(Axis axis, double trackingRateDegreesPerSecond)
    {
        _rateDegrees[Index(axis)] = trackingRateDegreesPerSecond;
        var rate = RateRequests(axis, trackingRateDegreesPerSecond, out var stopped);
        var sent = SubmitExpress([.. rate, .. AlternatePPec(axis, on: true)]);
        // Where the axis had to be stopped first, that stop is what ended the pulse.
        return stopped is null ? sent : [stopped, .. sent];
    }

    // With alternate pPEC the correction is off while the RA axis is pulsed. Sent after the rate, which is what times the pulse.
    private MountRequest[] AlternatePPec(Axis axis, bool on)
    {
        if (axis != Axis.Axis1 || !_settings.AlternatePPec || !_pPecOn) return [];
        if (on) return [PPecResume(RequestKind.Pulse, RetryPolicy.None)];
        _pPecSuspended = true;
        return [Request(axis, 'W', SkyWatcherProtocol.Hex24(3), Lane.Express, RequestKind.Pulse, RetryPolicy.None)];
    }

    // pPEC back on after a pulse; it stays owed until the mount has taken it.
    private MountRequest PPecResume(RequestKind kind, RetryPolicy retry)
    {
        var request = Request(Axis.Axis1, 'W', SkyWatcherProtocol.Hex24(2), Lane.Express, kind, retry);
        request.Done.Task.ContinueWith(
            done => { if (done.Result.IsOk) _pPecSuspended = false; },
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return request;
    }

    /// <inheritdoc />
    public HomeSensorReading ReadHomeSensor(Axis axis)
    {
        if (AdvancedInUse)
        {
            // 0x80000000 and 0x7FFFFFFF are the advanced set's "not passed" answers, as 0 and 0xFFFFFF are the old set's.
            var counter = Signed32(Ask(axis, 'X', "000B"));
            return counter switch
            {
                int.MinValue => new(HomeSensorState.AheadOfAxis),
                int.MaxValue => new(HomeSensorState.BehindAxis),
                _ => new(HomeSensorState.Tripped, counter / _resolution[Index(axis)])
            };
        }
        var value = Number(Ask(axis, 'q', SkyWatcherProtocol.Hex24(0)));
        return value switch
        {
            // Just after a reset: 000000 when the axis is clockwise (negative) of home, FFFFFF when counter-clockwise.
            0 => new(HomeSensorState.AheadOfAxis),
            0xFFFFFF => new(HomeSensorState.BehindAxis),
            _ => new(HomeSensorState.Tripped, value - Datum)
        };
    }

    /// <inheritdoc />
    public void ResetHomeSensor(Axis axis) => Ask(axis, 'W', "080000", RequestKind.Set);

    /// <inheritdoc />
    public void SetSnapPort(int port, bool on)
    {
        if (port is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(port), port, "Snap ports are 1 and 2");
        var axis = port == 1 ? Axis.Axis1 : Axis.Axis2;
        var kind = on ? RequestKind.Set : RequestKind.Stop;
        if (AdvancedInUse) AskX(axis, on ? "0500" : "0501", kind);
        else Ask(axis, 'O', on ? "1" : "0", kind);
    }

    /// <inheritdoc />
    public void ReleaseSnapPorts()
    {
        foreach (var axis in Axes)
            Link.Submit(AdvancedInUse
                ? Request(axis, 'X', "0501", Lane.Normal, RequestKind.Stop, new RetryPolicy(2))
                : Request(axis, 'O', "0", Lane.Normal, RequestKind.Stop, new RetryPolicy(2)));
    }

    /// <inheritdoc />
    public MountInformation ReadMountInformation()
    {
        var turn1 = StepsPerRevolution(Axis.Axis1);
        var turn2 = StepsPerRevolution(Axis.Axis2);
        return new MountInformation(
            ModelName(_model[0]), _versionText[0], turn1, turn2,
            WormSteps(Axis.Axis1), WormSteps(Axis.Axis2), _timerFrequency[0], _timerFrequency[1],
            Capabilities: string.Join(' ', _capabilityBits.Select(c => c ?? "N/A")),
            CanPPec: CanPPec, CanPolarLed: CanPolarLed, CanHomeSensor: HasHomeSensor,
            CanAdvancedCommandSet: SupportsAdvancedCommandSet,
            LowVoltageError: _lowVoltage, ControllerVoltage: ControllerVoltage(),
            Axis1Version: _versionText[0], Axis2Version: _versionText[1]);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // ---- Reading what the mount is --------------------------------------------------------------------------

    private void ReadVersion(Axis axis, CancellationToken cancellationToken)
    {
        var i = Index(axis);
        var data = Ask(axis, 'e', ct: cancellationToken);
        // The bytes are the version, its fraction and the model: =032723 is 3.39 on model 0x23.
        var first = HexByte(data, 0);
        var second = HexByte(data, 1);
        _model[i] = HexByte(data, 2);
        _version[i] = (first << 16) | (second << 8) | _model[i];
        _versionText[i] = $"{first}.{second:D2}";
        // Axis 1 speaks for the mount.
        if (axis == Axis.Axis1) SupportsAdvancedCommandSet = AdvancedSupported(_version[i], _model[i], first, second);
    }

    // The firmware has the advanced commands after 3.34.00, except where Sky-Watcher says not to use them.
    private static bool AdvancedSupported(int version, int model, int major, int minor) =>
        model == 165 && new Version(major, minor) < new Version(3, 40) ? false
        : version == 0x038207 ? false
        : version > 0x032200;

    private void ReadStepsPerRevolution(Axis axis, CancellationToken cancellationToken)
    {
        var i = Index(axis);
        var steps = Number(Ask(axis, 'a', ct: cancellationToken));
        // The first firmware of the GT mounts' controllers gives the wrong figure.
        if (_model[i] == 0x80) steps = 0x162B97;
        else if (_model[i] == 0x82) steps = 0x205318;
        if (AdvancedInUse)
        {
            // The advanced set counts finer: the factor is how many of its counts make one of the old set's.
            var counts = Signed32(Ask(axis, 'X', "0002", ct: cancellationToken));
            _resolution[i] = steps > 0 ? (int)Math.Max(1, counts / steps) : 1;
        }
        var custom = axis == Axis.Axis1 ? _settings.CustomStepsAxis1 : _settings.CustomStepsAxis2;
        _stepsPerRevolution[i] = custom > 0 ? custom : steps;
    }

    private string? ReadCapabilityBits(Axis axis, CancellationToken cancellationToken)
    {
        try
        {
            return Ask(axis, 'q', SkyWatcherProtocol.Hex24(1), ct: cancellationToken);
        }
        catch (MountException e) when (e.Status == ReplyStatus.DeviceError)
        {
            // A refusal other than !0 leaves nothing known. An EQ6, which has no capabilities command, answers !0,
            // and Value gives that as all zeroes.
            return null;
        }
    }

    private double? WormSteps(Axis axis)
    {
        try
        {
            // A worm's turn need not be a whole number of steps.
            return AdvancedInUse
                ? Signed32(Ask(axis, 'X', "000E")) / (double)_resolution[Index(axis)]
                : Number(Ask(axis, 's'));
        }
        catch (MountException e) when (e.Status == ReplyStatus.DeviceError)
        {
            return null;
        }
    }

    // Nobody documents whether the controller's flag goes out when the supply recovers or stays until power-off, so
    // it is not waited for. A report begins when the flag is first seen, or seen again after an asking without it,
    // and stands for one asking at least; it ends when the voltage reads at or above the low limit. A controller
    // that gives no voltage has only its flag to go by. A voltage that cannot be read throws and changes nothing.
    public SupplyReading ReadSupply()
    {
        var volts = ControllerVoltage();
        lock (_supply)
        {
            var seen = _lowVoltageSeen;
            _lowVoltageSeen = false;
            if (volts is not null) _voltageGiven = true;
            if (seen && !_lowVoltageBefore) _lowVoltageStands = true;
            else if (volts is >= SupplyReading.LowVolts || (volts is null && !_voltageGiven && !seen))
                _lowVoltageStands = false;
            _lowVoltageBefore = seen;
            return new(volts, _lowVoltageStands);
        }
    }

    // :qx030000 on axis 1, in hundredths of a volt. A controller without it refuses, or answers nothing but zero.
    private double? ControllerVoltage()
    {
        try
        {
            var hundredths = Number(Ask(Axis.Axis1, 'q', SkyWatcherProtocol.Hex24(3)));
            return hundredths > 0 ? hundredths / 100.0 : null;
        }
        catch (MountException e) when (e.Status == ReplyStatus.DeviceError)
        {
            return null;
        }
    }

    private static string ModelName(int model) => Models.TryGetValue(model, out var name) ? name : $"Sky-Watcher (model {model})";

    private static readonly Dictionary<int, string> Models = new()
    {
        [0] = "EQ6", [1] = "HEQ5", [2] = "EQ5", [3] = "EQ3", [4] = "EQ8", [5] = "AZ-EQ6", [6] = "AZ-EQ5",
        [7] = "Star Adventurer", [8] = "Star Adventurer Mini", [9] = "EQAL55", [10] = "Star Adventurer WiFi",
        [11] = "Avant", [12] = "Star Adventurer GTi", [26] = "EQM35", [32] = "EQ8-R", [33] = "EQ8", [34] = "AZ-EQ6",
        [35] = "EQ6-R", [36] = "NEQ6 Pro", [37] = "CQ350", [38] = "HEQ5-R", [48] = "EQ3", [49] = "EQ5", [50] = "EQM35"
    };

    // ---- Motion helpers -------------------------------------------------------------------------------------

    private ControllerStatus ReadStatus(Axis axis, CancellationToken ct = default, Lane lane = Lane.Normal)
    {
        var status = AdvancedInUse
            ? ParseAdvancedStatus(Ask(axis, 'X', "0001", ct: ct, lane: lane), _status[Index(axis)])
            : ParseStatus(Ask(axis, 'f', ct: ct, lane: lane));
        _status[Index(axis)] = status;
        return status;
    }

    private static AxisStatus ToAxisStatus(ControllerStatus status) => new(status.Running && status.Goto, !status.Running, status.Forward);

    // =ABC: A bit 0 is 1 for a slew and 0 for a goto, bit 1 is 1 backwards, bit 2 is 1 at high speed; B bit 0 is 1 while
    // moving; C bit 0 is 1 once the axis is initialised, and bit 2 once the supply has been low.
    private ControllerStatus ParseStatus(string data)
    {
        if (data.Length != 3) throw new FormatException($"A status is three digits: '{data}'");
        int a = HexDigit(data[0]), b = HexDigit(data[1]), c = HexDigit(data[2]);
        if ((c & 4) != 0) _lowVoltage = _lowVoltageSeen = true;
        return new ControllerStatus(
            Running: (b & 1) != 0, Goto: (a & 1) == 0, Backward: (a & 2) != 0, HighSpeed: (a & 4) != 0, Initialised: (c & 1) != 0);
    }

    // X0001: bit 0 is running, bit 6 initialised, bit 10 a low supply. It does not say which way or whether it is a
    // goto, so those stay as the last command left them.
    private ControllerStatus ParseAdvancedStatus(string data, ControllerStatus previous)
    {
        var bits = (int)SkyWatcherProtocol.ParseHex32(data);
        var running = (bits & 1) != 0;
        if ((bits & 0x400) != 0) _lowVoltage = _lowVoltageSeen = true;
        return previous with { Running = running, Goto = running && previous.Goto, Initialised = (bits & 0x40) != 0 };
    }

    // Eight digits of a signed count, most significant first, in the controller's own counts.
    private static string Field32(long counts) => ((int)counts).ToString("X8", CultureInfo.InvariantCulture);

    // Sixteen digits, a two's complement rate in counts a 1024th of a second: radians a second to the finer counts.
    private string RateField(Axis axis, double radiansPerSecond) =>
        ((long)Math.Round(radiansPerSecond * 1024 * _factorRadToStep[Index(axis)] * _resolution[Index(axis)]))
            .ToString("X16", CultureInfo.InvariantCulture);

    private long Position(Axis axis) => Signed32(Ask(axis, 'X', "0003")) / _resolution[Index(axis)];

    // The position in steps from zero, by whichever command set is in use.
    private long ReadSteps(Axis axis) => AdvancedInUse ? AdvancedSteps(axis) : Number(Ask(axis, 'j')) - Datum;

    // Both axes in one reply, which no other reply can be taken for. Only a mount that refuses that is asked for the
    // axis by itself, whose reply looks like any other eight digits, and so is asked twice. A read that gets no
    // answer, or a garbled one, is a failure: nothing else is tried.
    private long AdvancedSteps(Axis axis)
    {
        try
        {
            var request = Request(Axis.Axis1, 'X', PositionsAndTime, Lane.Normal, RequestKind.Query, new RetryPolicy(2));
            var reply = Send(request, 'X', Axis.Axis1);
            var steps = BothAxes(reply)[Index(axis)];
            CheckClockMoved(long.Parse(reply[16..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture), request);
            return steps;
        }
        catch (MountException e) when (e.Status == ReplyStatus.DeviceError)
        {
            return ReadTwice(axis, () => Position(axis));
        }
    }

    private long[] BothAxes(string data) => data.Length == 32
        ? [Signed32(data[..8]) / _resolution[0], Signed32(data[8..16]) / _resolution[1]]
        : throw new MountException($"The positions reply is 32 digits: '{data}'", ReplyStatus.BadLength);

    private long ReadTwice(Axis axis, Func<long> read)
    {
        var first = read();
        var second = read();
        if (Math.Abs(Degrees(axis, second - first)) > ReadingsAgreeWithin)
            throw new MountException(
                $"Two readings of {axis} disagree, {first} and {second} steps; it is not moved", ReplyStatus.BadChars);
        return second;
    }

    // A mount whose firmware says it has the advanced set is asked for both axes once. One that refuses, or answers
    // out of shape, is run on the older set. No answer at all fails the connection, as any other question would.
    private void ProbeBothAxes(CancellationToken ct)
    {
        try
        {
            Ask(Axis.Axis1, 'X', PositionsAndTime, ct: ct);
        }
        catch (MountException e) when (e.Status is ReplyStatus.DeviceError or ReplyStatus.BadLength or ReplyStatus.BadChars)
        {
            _bothAxesRefused = true;
            System.Diagnostics.Trace.TraceWarning(
                "The mount did not answer the read of both axes ({0}); the older commands are used", e.Message);
        }
    }

    // X04: the target in counts, then the rate the slew is to run at, 0 for the controller's own.
    private void AdvancedGoTo(Axis axis, long target, long from)
    {
        var i = Index(axis);
        var goTo = "04" + Field32(target * _resolution[i]) + 0L.ToString("X16", CultureInfo.InvariantCulture);
        try
        {
            Ask(axis, 'X', goTo, RequestKind.Motion);
        }
        catch (MountException e) when (e.Status != ReplyStatus.DeviceError)
        {
            // The target is a place, so asking again moves the axis no further. Its status could not say whether the
            // first was taken: an axis that was tracking runs either way.
            Ask(axis, 'X', goTo, RequestKind.Motion);
        }
        _status[i] = _status[i] with { Running = true, Goto = true, Backward = target < from, HighSpeed = false };
    }

    private string AskX(Axis axis, string data, RequestKind kind, CancellationToken ct = default) => Ask(axis, 'X', data, kind, ct);

    private static long Signed32(string data) => (int)SkyWatcherProtocol.ParseHex32(data);

    // :G data: the mode (0 high-speed goto, 1 low-speed slew, 2 low-speed goto, 3 high-speed slew) then the direction,
    // which is 0 forward and 1 backward, plus 2 in the southern hemisphere.
    private string Mode(int mode, int direction) =>
        $"{mode}{direction + (_settings.SouthernHemisphere ? 2 : 0)}";

    // The :I value: timer ticks for each motor step, which is the timer frequency over the steps a second.
    private long StepPeriod(Axis axis, double radiansPerSecond)
    {
        var i = Index(axis);
        var period = (long)Math.Round(1 / radiansPerSecond * _factorRadRateToInt[i], MidpointRounding.AwayFromZero);
        // One firmware of the EQ6 runs three ticks fast.
        if (_version[0] is 0x010600 or 0x010601) period -= 3;
        return Math.Clamp(period, 3, 0xFFFFFF);
    }

    // :J, which starts an axis of the older set that was brought to rest to be set up. A start is never sent twice, as
    // a move already finished would be made again; if its reply is lost, a running axis shows that it was taken.
    private void Begin(Axis axis)
    {
        try
        {
            Ask(axis, 'J', null, RequestKind.Motion);
        }
        catch (MountException e) when (e.Status != ReplyStatus.DeviceError)
        {
            if (!ReadStatus(axis).Running) throw;
            System.Diagnostics.Trace.TraceWarning("The start of {0} was confirmed by its status: {1}", axis, e.Message);
        }
    }

    // How long ago a timestamp of the link's clock was: the driver's own limits are timed by that clock.
    private TimeSpan Since(long timestamp) => _clock!.GetElapsedTime(timestamp, _clock.GetTimestamp());

    // Stops the axis and waits for it to stop, asking again if it does not.
    private void StopAndWait(Axis axis, bool onlyIfRunning = false)
    {
        if (onlyIfRunning && !ReadStatus(axis).Running) return;
        var began = _clock!.GetTimestamp();
        for (var attempt = 0; Since(began) < TimeSpan.FromSeconds(3.5); attempt++)
        {
            if (attempt % 5 == 0) Ask(axis, 'K', null, RequestKind.Stop);
            if (!ReadStatus(axis).Running) return;
            Thread.Sleep(25);
        }
        throw new MountException($"Axis {SkyWatcherProtocol.AxisDigit(axis)} did not stop", ReplyStatus.NoReply);
    }

    // True where the axis may not be doing what was last sent: a stop asked for since, or a start the mount did not take.
    private bool StopPending(int index) =>
        Volatile.Read(ref _stopsAsked[index]) != _stopsAtStart[index]
        || _pulseStarts[index]?.Any(r => r.Done.Task is { IsCompleted: true, Result.IsOk: false }) == true;

    // Brings an axis to rest for a pulse, on the express lane: the ordinary lane is held back while a pulse's end is
    // due. Returns the first stop it sent, or null if the axis was already at rest.
    private MountRequest? RestForPulse(Axis axis)
    {
        if (!ReadStatus(axis, lane: Lane.Express).Running) return null;
        MountRequest? first = null;
        var began = _clock!.GetTimestamp();
        for (var attempt = 0; Since(began) < TimeSpan.FromSeconds(3.5); attempt++)
        {
            if (attempt % 5 == 0)
            {
                var stop = Request(axis, 'K', null, Lane.Express, RequestKind.Stop, new RetryPolicy(2));
                Send(stop, 'K', axis);
                first ??= stop;
            }
            if (!ReadStatus(axis, lane: Lane.Express).Running) return first;
            Thread.Sleep(25);
        }
        throw new MountException($"Axis {SkyWatcherProtocol.AxisDigit(axis)} did not stop for a pulse", ReplyStatus.NoReply);
    }

    // The requests that give an axis a rate while it may or may not be moving, for a guide pulse: a new :I if it is
    // already moving that way at low speed, else the whole start, after bringing the axis to rest, as :G needs.
    private MountRequest[] RateRequests(Axis axis, double degreesPerSecond, out MountRequest? stopped)
    {
        stopped = null;
        var i = Index(axis);
        var rate = degreesPerSecond * Math.PI / 180;
        var speed = Math.Abs(rate);
        if (speed <= Sidereal / 1000) return [StopRequest(axis, instant: false)];
        if (AdvancedInUse)
        {
            _status[i] = _status[i] with { Running = true, Goto = false, Backward = rate < 0, HighSpeed = false };
            return [Request(axis, 'X', "02" + RateField(axis, rate), Lane.Express, RequestKind.Pulse, RetryPolicy.None)];
        }
        var high = speed > LowSpeedMargin;
        var period = SkyWatcherProtocol.Hex24(StepPeriod(axis, high ? speed / _highSpeedRatio[i] : speed));
        var forward = rate > 0;
        var asked = Volatile.Read(ref _stopsAsked[i]);
        var status = _status[i];
        var pending = StopPending(i);
        if (!pending && status.Running && !status.Goto && !high && !status.HighSpeed && status.Forward == forward)
            return [Request(axis, 'I', period, Lane.Express, RequestKind.Pulse, RetryPolicy.None)];
        if (pending || status.Running)
        {
            stopped = RestForPulse(axis);
            // Someone told the axis to stop while it was being waited for: it is not started again.
            if (Volatile.Read(ref _stopsAsked[i]) != asked) return [StopRequest(axis, instant: false)];
            status = _status[i];
        }
        _stopsAtStart[i] = asked;
        _status[i] = status with { Running = true, Goto = false, Backward = !forward, HighSpeed = high };
        return _pulseStarts[i] =
        [
            Request(axis, 'G', Mode(high ? 3 : 1, forward ? 0 : 1), Lane.Express, RequestKind.Pulse, RetryPolicy.None),
            Request(axis, 'I', period, Lane.Express, RequestKind.Pulse, RetryPolicy.None),
            Request(axis, 'J', null, Lane.Express, RequestKind.Pulse, RetryPolicy.None)
        ];
    }

    private IReadOnlyList<MountRequest> SubmitExpress(MountRequest[] requests)
    {
        Link.SubmitGroup(requests);
        // The caller times the pulse from the first of what is returned: where an axis is started, :J is what moves it.
        return [.. requests.OrderBy(r => r.Payload[1] == (byte)'J' ? 0 : 1)];
    }

    private MountRequest StopRequest(Axis axis, bool instant)
    {
        Interlocked.Increment(ref _stopsAsked[Index(axis)]);
        return Request(axis, instant ? 'L' : 'K', null, Lane.Express, RequestKind.Stop, new RetryPolicy(2));
    }

    // ---- Talking to the mount -------------------------------------------------------------------------------

    private MountRequest Request(Axis axis, char command, string? data, Lane lane, RequestKind kind, RetryPolicy retry) => new(
        Interlocked.Increment(ref _seq), lane, SkyWatcherProtocol.Command(axis, command, data),
        SkyWatcherProtocol.ReplyFor(command, data), retry, _firstByte, Gap, kind);

    private string Ask(Axis axis, char command, string? data = null, RequestKind kind = RequestKind.Query,
        CancellationToken ct = default, Lane lane = Lane.Normal)
    {
        var retry = kind is RequestKind.Query or RequestKind.Set or RequestKind.Stop ? new RetryPolicy(2) : RetryPolicy.None;
        return Send(Request(axis, command, data, lane, kind, retry), command, axis, ct);
    }

    private string Send(MountRequest request, char command, Axis axis, CancellationToken ct = default) =>
        Value(Answered(request, command, axis, ct), command);

    private MountResponse Answered(MountRequest request, char command, Axis axis, CancellationToken ct = default)
    {
        Link.Submit(request);
        if (!request.Done.Task.Wait((int)Answer.TotalMilliseconds, ct))
            throw new MountException($"No answer to :{command}{SkyWatcherProtocol.AxisDigit(axis)}", ReplyStatus.NoReply);
        return request.Done.Task.Result;
    }

    private static string Value(MountResponse response, char command)
    {
        if (response.IsOk) return Encoding.ASCII.GetString(response.Data);
        if (response.Status == ReplyStatus.DeviceError)
        {
            var reply = "!" + Encoding.ASCII.GetString(response.Data);
            // Controllers that lack a command answer !0; for these that is the same as an empty answer. A controller
            // without :P (the ST-4 speed) or :W (switches) is left as it is, not refused.
            if (reply == "!0" && command == 'q') return "000000";
            if (reply == "!0" && command is 'W' or 'P') return "";
            throw new MountException($":{command} failed: {SkyWatcherProtocol.ErrorMeaning(reply)}", ReplyStatus.DeviceError);
        }
        throw new MountException($"Request {response.Seq} failed: {response.Message ?? response.Status.ToString()}", response.Status);
    }

    // ---- Numbers --------------------------------------------------------------------------------------------

    private static long Number(string data) => SkyWatcherProtocol.ParseHex24(data);

    private static int HexByte(string data, int index) =>
        int.Parse(data.AsSpan(index * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    private static int HexDigit(char digit) => Convert.ToInt32(digit.ToString(), 16);

    private double Degrees(Axis axis, long steps) => steps * 360.0 / StepsPerRevolution(axis);

    private static int Index(Axis axis) => (int)axis;

    private static readonly Axis[] Axes = [Axis.Axis1, Axis.Axis2];
}
