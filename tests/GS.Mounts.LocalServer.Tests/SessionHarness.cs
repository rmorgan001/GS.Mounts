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
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Timing;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Tests;

public sealed class RecordingMonitor : IMonitor
{
    public ConcurrentQueue<(MonitorType Type, int Slot, string Message)> Entries { get; } = new();
    public ConcurrentQueue<PulseEntry> Pulses { get; } = new();

    /// <summary>The same entries with all their columns.</summary>
    public ConcurrentQueue<(MonitorDevice Device, MonitorCategory Category, MonitorType Type, string Method,
        string Message)> Records { get; } = new();

    /// <summary>Told each message on the thread that logs it, which a test can hold up there.</summary>
    public Action<string>? Heard { get; set; }

    public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => true;

    public void Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
        [CallerMemberName] string method = "")
    {
        Records.Enqueue((device, category, type, method, message));
        Entries.Enqueue((type, slot, message));
        Heard?.Invoke(message);
    }

    public void Pulse(PulseEntry pulse) => Pulses.Enqueue(pulse);

    public ConcurrentQueue<(int Slot, string Chart, string Line)> ChartLines { get; } = new();

    public void Chart(int slot, string chart, IReadOnlyList<string> lines)
    {
        foreach (var line in lines) ChartLines.Enqueue((slot, chart, line));
    }
}

public sealed class SameCoordinates : ICelestialTransform
{
    public EquatorialCoordinates J2000ToTopocentric(EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false) => j2000;

    public EquatorialCoordinates TopocentricToJ2000(EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false) =>
        topocentric;
}

public sealed class NoLinkLog : ILinkLog
{
    public void Add(in LinkLogEntry entry) { }
}

/// <summary>Real settings, clock, link and simulator; settings in a folder of their own.</summary>
public sealed class SessionHarness : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-session-" + Guid.NewGuid().ToString("N"));
    private readonly HighResolutionWaiter _waiter;

    public MountClock Clock { get; } = new();
    /// <summary>Where the slots' Gym keeps what it knows.</summary>
    public string GymFolder => Path.Combine(_folder, "Gym");

    public string SettingsFile => Path.Combine(_folder, "settings.json");
    public SettingsService Settings { get; }
    public RecordingMonitor Monitor { get; } = new();
    public SimulatorDriverFactory Simulator { get; } = new();
    public SessionServices Services { get; }

    /// <summary>The server's process sampler, not started: tests take samples themselves.</summary>
    public Infrastructure.Diagnostics.ProcessSampler Process { get; }

    /// <summary>The programs the sessions see: none but those a test adds.</summary>
    internal FakeProcessTable Processes { get; } = new();

    /// <summary>What a stage is told when no test has given it a PHD2 to reach for.</summary>
    public const string NoPhd = "The tests have no PHD2 to reach for";

    /// <summary>
    /// What a drift alignment reaches for PHD2: a test's own stand-in for it. Until a test sets one it is a PHD2 that
    /// is not running. PHD2's own event server is never reached for, since one may be running on the computer the
    /// tests run on, and a stage would have it stop guiding and change its guide mode.
    /// </summary>
    public Func<DriftSettings, CancellationToken, Task<Infrastructure.Phd.IPhdGuide>>? Phd { get; set; }

    public SlotManager Slots { get; }
    public Infrastructure.Sites.SiteManager Sites { get; }

    public SessionHarness(params Abstractions.Drivers.IMountDriverFactory[] more) : this(false, more)
    {
    }

    /// <summary>The alerts the sessions raise, when asked for; null otherwise.</summary>
    public Infrastructure.Alerts.AlertService? Alerts { get; }

    /// <param name="withAlerts">The sessions raise alerts.</param>
    /// <param name="more">Drivers besides the simulator.</param>
    public SessionHarness(bool withAlerts, params Abstractions.Drivers.IMountDriverFactory[] more)
    {
        if (withAlerts) Alerts = new Infrastructure.Alerts.AlertService(Monitor);
        _waiter = new HighResolutionWaiter(Clock);
        Settings = new SettingsService(_folder, [Simulator, .. more]);
        Sites = new Infrastructure.Sites.SiteManager(_folder, Settings);
        Process = new Infrastructure.Diagnostics.ProcessSampler(
            Clock, Infrastructure.Diagnostics.ProcessSampler.Read, Environment.ProcessorCount);
        Services = new SessionServices
        {
            Process = Process,
            Sites = Sites, Settings = Settings, Clock = Clock, Time = Clock, Waiter = _waiter, Celestial = new SameCoordinates(),
            Monitor = Monitor, LinkLog = new NoLinkLog(), Claims = new TransportClaims(), Drivers = [Simulator, .. more],
            PecFolder = Path.Combine(_folder, "Pec"), PointingModelFolder = Path.Combine(_folder, "PointingModels"),
            Alerts = Alerts, Processes = Processes, GymFolder = GymFolder,
            // A page the tests speak for is not lost because the computer is busy, nor a move late.
            GymTimes = new GymOptions { PageSilence = TimeSpan.FromMinutes(10), Settle = TimeSpan.FromSeconds(30) },
            // Always the tests' own: left out, a drift alignment would connect to PHD2's event server.
            ConnectPhd = (settings, token) => Phd is { } phd
                ? phd(settings, token)
                : Task.FromException<Infrastructure.Phd.IPhdGuide>(new Infrastructure.Phd.PhdException(NoPhd))
        };
        Slots = new SlotManager(Services);
        Configure(1);
    }

    public static SlotSettings Simulated(int slot) => new()
    {
        Slot = slot, DriverId = "Simulator", Site = new ObservingSite(51.5, 0, 0),
        Limits = new LimitSettings(-90, 20, 20), PollIntervalActiveMs = 20, PollIntervalIdleMs = 50,
        // The tests command mounts through the mount API as well as ASCOM.
        ControlMode = ControlMode.Shared,
        DriverSettings = new JsonObject()
    };

    public void Configure(int slot, Func<SlotSettings, SlotSettings>? change = null) =>
        Settings.Save(change?.Invoke(Simulated(slot)) ?? Simulated(slot));

    public MountSession Session(int slot = 1) => Slots[slot];

    // The limit is for a computer far slower and busier than the one a test was written on: what is waited for is
    // expected, so a run that passes never waits it out.
    public static void Until(Func<bool> condition, string what, int seconds = 30)
    {
        if (!SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(seconds)))
            throw new TimeoutException($"Waited for {what}");
    }

    /// <summary>
    /// Asks the mount where it is, through its link, and waits for the answers. The link sends what it is given in the
    /// order it came, stops and pulses first: so when this is answered, everything given to the link before it has
    /// been sent, and counted. Returns how many requests the asking was.
    /// </summary>
    public static int AskThrough(ActiveMount mount)
    {
        var asked = mount.Driver.BuildPoll();
        mount.Link.SubmitGroup(asked);
        Until(() => asked.All(request => request.Done.Task.IsCompleted), "the mount to answer what it was asked");
        return asked.Count;
    }

    public void Dispose()
    {
        Slots.Dispose();
        Process.Dispose();
        Alerts?.Dispose();
        _waiter.Dispose();
        Clock.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }
}
