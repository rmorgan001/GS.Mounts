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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A mount for the watchdog to stop and park, which says what it was asked.</summary>
internal sealed class FakeWatchdogTarget : IWatchdogTarget
{
    // Written by the thread that a stop or a park is asked on, while a test looks at what was asked.
    private readonly ConcurrentQueue<string> _calls = new();

    public double[] Rates { get; } = new double[2];

    /// <summary>What it has been asked so far, in order: a copy, which later calls do not change.</summary>
    public IReadOnlyList<string> Calls => _calls.ToArray();

    public bool Parked { get; set; }
    public bool Tracking { get; set; }
    public bool Moving { get; set; }
    public bool Finishing { get; set; }
    public WatchdogHold Hold { get; set; }

    public bool Busy
    {
        set => Hold = value ? WatchdogHold.AutoHome : WatchdogHold.None;
    }

    public bool HasParkPosition { get; set; } = true;
    public Func<Axis, Task<bool>>? OnStopAxis { get; set; }
    public Func<Task<bool>>? OnPark { get; set; }
    public string? ParkedAt { get; private set; }
    public Func<Axis, double>? OnMoveRate { get; set; }
    public Action? OnStopTracking { get; set; }

    public double MoveRate(Axis axis) => OnMoveRate?.Invoke(axis) ?? Rates[(int)axis];

    public Task<bool> StopAxisAsync(Axis axis)
    {
        _calls.Enqueue($"stop {axis}");
        if (OnStopAxis is { } custom) return custom(axis);
        Rates[(int)axis] = 0;
        return Task.FromResult(true);
    }

    public void StopAll()
    {
        _calls.Enqueue("stop all");
        Rates[0] = Rates[1] = 0;
        Tracking = false;
    }

    public Task<bool> ParkAsync(string? position)
    {
        _calls.Enqueue(position is null ? "park" : $"park {position}");
        ParkedAt = position;
        if (OnPark is { } custom) return custom();
        Parked = true;
        Tracking = false;
        return Task.FromResult(true);
    }

    public bool HeldOpen { get; set; }

    private readonly ConcurrentQueue<long> _released = new();

    /// <summary>The clients it was asked to drop, each once however often it was asked.</summary>
    public IReadOnlyList<long> Released => [.. _released.Distinct()];

    public void Release(long client) => _released.Enqueue(client);

    /// <summary>How many times it was asked to close the mount if nobody uses it.</summary>
    public int Closes { get; private set; }

    public Task CloseIfUnusedAsync()
    {
        Closes++;
        return Task.CompletedTask;
    }

    public void StopTracking()
    {
        _calls.Enqueue("stop tracking");
        OnStopTracking?.Invoke();
        Tracking = false;
    }
}

/// <summary>A watchdog with a clock the test moves, a real registry, and real alerts.</summary>
internal sealed class WatchdogRig : IDisposable
{
    public const long PerSecond = 1000;
    public long Now { get; set; } = 1_000_000;
    public FakeWatchdogTarget Target { get; } = new();
    public ConnectionRegistry Clients { get; } = new();
    public FakeProcessTable Processes { get; } = new();
    public AlertService Alerts { get; } = new(new RecordingMonitor());
    // Written by the thread that a park or a stop ends on, while a test looks for the line.
    public ConcurrentQueue<string> Log { get; } = new();
    public WatchdogSettings Settings { get; set; } = new() { On = true };
    public ClientWatchdog Dog { get; }

    public WatchdogRig(TimeSpan? stopDeadline = null) => Dog = new ClientWatchdog(1, Target, Clients, () => Settings,
        () => Now, PerSecond, Alerts, Log.Enqueue, () => "GS Mount 1", stopDeadline, Processes);

    /// <summary>Moves the clock, then checks, once a second as the timer does.</summary>
    public void Pass(double seconds)
    {
        var end = Now + (long)(seconds * PerSecond);
        while (Now < end)
        {
            Now = Math.Min(Now + PerSecond, end);
            Dog.Tick();
        }
    }

    public void Call(long client) => Clients.Touch(client, Now);

    public IReadOnlyList<Alert> Open(string key) => [.. Alerts.All().Where(a => a.Key == key)];

    public void Dispose()
    {
        Dog.Dispose();
        Alerts.Dispose();
    }
}

/// <summary>
/// A process table with no real processes: what is added is running until it exits. It is asked from the test's
/// thread, the session's and the watchdog's, so what it keeps is read and written under a lock.
/// </summary>
internal sealed class FakeProcessTable : IProcessTable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<int, ProcessIdentity> _running = [];
    private int _identifyCalls;
    private int _isRunningCalls;
    private volatile bool _throw;
    private Action<ProcessIdentity>? _onAsked;

    public int IdentifyCalls => Volatile.Read(ref _identifyCalls);
    public int IsRunningCalls => Volatile.Read(ref _isRunningCalls);

    public bool Throw
    {
        get => _throw;
        set => _throw = value;
    }

    public void Add(ProcessIdentity identity)
    {
        lock (_gate) _running[identity.Pid] = identity;
    }

    public void Exit(int pid)
    {
        lock (_gate) _running.Remove(pid);
    }

    public void ReplaceStart(int pid)
    {
        lock (_gate) _running[pid] = _running[pid] with { StartTicks = _running[pid].StartTicks + 1 };
    }

    public ProcessIdentity? Identify(int pid)
    {
        Interlocked.Increment(ref _identifyCalls);
        if (Throw) throw new InvalidOperationException("table down");
        lock (_gate) return _running.GetValueOrDefault(pid);
    }

    /// <summary>
    /// What happens between the watchdog's asking whether a program runs and its being answered. It is called
    /// outside the lock: a test waits in it, and changes the table from it.
    /// </summary>
    public Action<ProcessIdentity>? OnAsked
    {
        get => Volatile.Read(ref _onAsked);
        set => Volatile.Write(ref _onAsked, value);
    }

    public bool IsRunning(ProcessIdentity identity)
    {
        Interlocked.Increment(ref _isRunningCalls);
        OnAsked?.Invoke(identity);
        if (Throw) throw new InvalidOperationException("table down");
        lock (_gate) return _running.TryGetValue(identity.Pid, out var now) && now.StartTicks == identity.StartTicks;
    }
}
