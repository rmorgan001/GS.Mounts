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
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A link with no wire: each request runs in the controller as it is submitted.</summary>
public sealed class DirectLink(VirtualController controller, FakeClock clock) : IMountLink
{
    private readonly Lock _gate = new();

    /// <summary>Runs after each command, on the sender's thread.</summary>
    public Action<string>? Sending { get; set; }

    /// <summary>Changes a command on its way to the controller, to make the mount misbehave.</summary>
    public Func<string, string>? Alter { get; set; }

    /// <summary>Changes a reply on its way back, given the command it answers.</summary>
    public Func<string, string, string>? AlterReply { get; set; }

    /// <summary>Every command sent, in order.</summary>
    public List<string> Sent { get; } = [];

    /// <summary>The commands sent so far, for a test that looks while another thread is still sending.</summary>
    public string[] SentSoFar()
    {
        lock (_gate) return [.. Sent];
    }

    public LinkState State { get; set; } = LinkState.Connected;
    public LinkStatistics Statistics => throw new NotSupportedException();

    public void Submit(MountRequest request)
    {
        var command = Encoding.ASCII.GetString(request.Payload).TrimEnd('\r');
        request.SendStartTicks = request.SendEndTicks = clock.GetTimestamp();
        string reply;
        lock (_gate)
        {
            Sent.Add(command);
            reply = controller.Execute(Alter?.Invoke(command) ?? command, clock.GetTimestamp());
            reply = AlterReply?.Invoke(command, reply) ?? reply;
        }
        Sending?.Invoke(command);
        var ok = reply[0] == '=';
        request.Done.SetResult(new MountResponse(request.Seq, ok ? ReplyStatus.Ok : ReplyStatus.DeviceError,
            Encoding.ASCII.GetBytes(reply[1..]), ok ? null : reply));
    }

    public void SubmitGroup(IReadOnlyList<MountRequest> requests)
    {
        foreach (var request in requests) Submit(request);
    }

    public IDisposable ReserveExpress(long dueTimestamp) => throw new NotSupportedException();
    public void EmergencyShutdown(Action submitStops, TimeSpan deadline) => throw new NotSupportedException();
}

/// <summary>Stands in for the pulse workers, so that a test decides how long a pulse lasts.</summary>
public sealed class FakePulses : IPulseControl
{
    private readonly bool[] _busy = new bool[2];

    public List<(Axis Axis, double Rate, int Milliseconds)> Started { get; } = [];

    /// <summary>The time each start was told the request arrived and the lock was held, by the clock.</summary>
    public List<(long Received, long Locked)> Stamps { get; } = [];

    public int Cancelled { get; private set; }

    /// <summary>A pulse that will not end.</summary>
    public bool CancelFails { get; set; }

    public bool IsPulsing(Axis axis) => _busy[(int)axis];

    public void Pulse(
        Axis axis, double guideRateDegreesPerSecond, int milliseconds, int backlashMilliseconds = 0,
        long receivedTicks = 0, long lockedTicks = 0)
    {
        if (_busy[(int)axis]) throw new InvalidOperationException("busy");
        Started.Add((axis, guideRateDegreesPerSecond, milliseconds));
        Stamps.Add((receivedTicks, lockedTicks));
        _busy[(int)axis] = true;
    }

    public void Finish(Axis axis) => _busy[(int)axis] = false;

    public void Cancel()
    {
        if (CancelFails) throw new TimeoutException("A guide pulse did not end");
        if (_busy[0] || _busy[1]) Cancelled++;
        _busy[0] = _busy[1] = false;
    }
}

/// <summary>Adds an hour of right ascension going from J2000, so that a conversion is easy to see.</summary>
public sealed class ShiftingTransform : ICelestialTransform
{
    /// <summary>Whether each conversion asked for refraction.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<bool> Refracted { get; } = new();

    public EquatorialCoordinates J2000ToTopocentric(EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false)
    {
        Refracted.Enqueue(refraction);
        return j2000 with { RightAscensionHours = Angles.Normalize24(j2000.RightAscensionHours + 1) };
    }

    public EquatorialCoordinates TopocentricToJ2000(EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false)
    {
        Refracted.Enqueue(refraction);
        return topocentric with { RightAscensionHours = Angles.Normalize24(topocentric.RightAscensionHours - 1) };
    }
}

/// <summary>The pointing layer over the simulator driver and controller, on a fake clock.</summary>
public sealed class LayerHarness : IDisposable
{
    public FakeClock Clock { get; } = new();
    public VirtualController Controller { get; }
    public SimulatorDriver Driver { get; } = new();
    public DirectLink Link { get; }
    public FakePulses Pulses { get; } = new();
    public PointingOptions Options { get; }
    public PointingLayer Layer { get; }

    public AxisGeometry Geometry { get; }
    public List<string> Faults { get; } = [];
    public List<bool> ParkChanges { get; } = [];

    /// <summary>Reset to hold a running slew where it is.</summary>
    public ManualResetEventSlim Run { get; } = new(true);

    /// <summary>Told of each wait of a motion before it is taken; <see cref="Run"/> reset here holds that wait.</summary>
    public Action<TimeSpan>? OnPause { get; set; }

    /// <summary>Runs as a wait of a motion ends, once it is settled that the wait was not cut short.</summary>
    public Action<TimeSpan>? AfterPause { get; set; }

    public LayerHarness(
        AlignmentMode mode = AlignmentMode.GermanPolar, double latitude = 51.5,
        Func<SlotSettings, SlotSettings>? slot = null, Func<PointingOptions, PointingOptions>? options = null,
        SimulatorSettings? simulator = null, bool start = true, Action<LayerHarness>? beforeStart = null, ICelestialTransform? celestial = null)
    {
        var settings = new SlotSettings
        {
            Slot = 1, DriverId = "Simulator", Site = new ObservingSite(latitude, -1.5, 100),
            Limits = new LimitSettings(-90, 20, 20)
        };
        settings = slot?.Invoke(settings) ?? settings;
        var sim = (simulator ?? new SimulatorSettings()) with { MountType = mode, LatitudeDegrees = latitude };
        Controller = new VirtualController(Clock, sim);
        Link = new DirectLink(Controller, Clock);
        Driver.Attach(Link, settings, Clock);
        Driver.Initialize(CancellationToken.None);
        var built = PointingOptionsFactory.From(settings, mode, sim.Capabilities);
        Options = options?.Invoke(built) ?? built;
        Geometry = new AxisGeometry(Options.Geometry);
        Layer = new PointingLayer(Options, Driver, Position, Clock.Time, Pause, Pulses, celestial ?? new ShiftingTransform(), Driver);
        Layer.Faulted += (_, message) => Faults.Add(message);
        Layer.ParkedChanged += (_, value) => ParkChanges.Add(value);
        beforeStart?.Invoke(this);
        if (start) Layer.Start();
    }

    public AxisPosition Position()
    {
        var requests = Driver.BuildPoll();
        foreach (var request in requests) Link.Submit(request);
        var poll = Driver.ParsePoll(requests.Select(r => r.Done.Task.GetAwaiter().GetResult()).ToArray());
        return new(poll.Axis1.Degrees, poll.Axis2.Degrees);
    }

    private bool Pause(TimeSpan delay, CancellationToken token)
    {
        OnPause?.Invoke(delay);
        try
        {
            Run.Wait(token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        Clock.Advance(delay.TotalSeconds);
        var whole = !token.IsCancellationRequested;
        AfterPause?.Invoke(delay);
        return whole;
    }

    public double Lst() => Layer.SiderealTimeHours;

    /// <summary>The topocentric position at an hour angle (hours, west positive) and declination.</summary>
    public EquatorialCoordinates At(double hourAngleHours, double declination) =>
        new(Angles.Normalize24(Lst() - hourAngleHours), declination);

    public EquatorialCoordinates Pointing() => Geometry.ToEquatorial(Geometry.MountToApp(Position()), Lst());

    public HorizontalCoordinates Horizontal() => Geometry.ToHorizontal(Geometry.MountToApp(Position()));

    /// <summary>Distance on the sky between the mount's pointing and a position, in arcseconds.</summary>
    public double ErrorArcseconds(EquatorialCoordinates target)
    {
        var actual = Pointing();
        var ra = Angles.Normalize12(actual.RightAscensionHours - target.RightAscensionHours) * 15
                 * Math.Cos(target.DeclinationDegrees * Math.PI / 180);
        var dec = actual.DeclinationDegrees - target.DeclinationDegrees;
        return Math.Sqrt(ra * ra + dec * dec) * 3600;
    }

    /// <summary>Lets time pass, updating the layer as the poll loop would.</summary>
    public void Elapse(double seconds, double step = 0.5)
    {
        for (var done = 0.0; done < seconds - 1e-9; done += step)
        {
            Clock.Advance(Math.Min(step, seconds - done));
            Layer.Update();
        }
    }

    /// <summary>
    /// Lets time pass until a limit has stopped the mount, and no further. A park the limit asks for runs on a thread
    /// of its own and moves this same clock: time let pass here meanwhile could run out the time its slew is given.
    /// </summary>
    public void ElapseUntilStoppedByALimit(double atMost, double step = 5)
    {
        for (var done = 0.0; done < atMost && Faults.Count == 0; done += step) Elapse(step, step);
        Faults.ShouldHaveSingleItem().ShouldContain("limit was passed");
    }

    /// <summary>Tracks and slews to a target.</summary>
    public void SlewTo(EquatorialCoordinates target)
    {
        Layer.Tracking = true;
        Layer.SlewToCoordinates(target);
    }

    public void WaitWhileSlewing() =>
        SpinWait.SpinUntil(() => !Layer.Slewing, TimeSpan.FromSeconds(30)).ShouldBeTrue("still slewing");

    /// <summary>
    /// Gives a command while a motion is held, then lets time run once the motion has ended, so that the
    /// command can wait for the axes to stop.
    /// </summary>
    public async Task Interrupt(Task motion, Action command)
    {
        var commanded = Task.Run(command);
        SpinWait.SpinUntil(() => motion.IsCompleted, TimeSpan.FromSeconds(30)).ShouldBeTrue("the motion continued");
        Run.Set();
        await commanded.WaitAsync(TimeSpan.FromSeconds(30));
    }

    public void Dispose()
    {
        Run.Set();
        Layer.Dispose();
    }
}
