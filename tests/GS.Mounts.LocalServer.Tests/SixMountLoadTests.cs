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
using System.Diagnostics;
using System.Globalization;
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.State;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;
using Xunit.Abstractions;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A test that runs only when asked, as it takes minutes: set <c>GS_LOAD_TEST=1</c>.</summary>
public sealed class LoadFactAttribute : FactAttribute
{
    public const string Switch = "GS_LOAD_TEST";

    public LoadFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(Switch) is not ("1" or "true"))
            Skip = $"A load test: set {Switch}=1 to run it (GS_LOAD_SECONDS sets how long, 60 by default)";
    }
}

/// <summary>
/// All six slots, each a simulator, kept busy at once for a time: guide pulses, slews, axis moves, rate changes and
/// state reads from several threads for every mount. Collects the figures of the work done, of every link and of the
/// process, writes them to <c>out\load</c> and fails if a link is not healthy at the end.
/// </summary>
/// <remarks>
/// Simulators only. Nothing here may be pointed at a real mount: it slews, pulses and moves axes without pause.
/// <c>GS_LOAD_SECONDS</c> sets the length (60 s by default).
/// </remarks>
public sealed class SixMountLoadTests(ITestOutputHelper output) : IDisposable
{
    private const int Mounts = 6;
    /// <summary>Set to <c>1</c> to make mount 6 the real Sky-Watcher of the server's own settings. The server must be stopped.</summary>
    private const string RealSwitch = "GS_LOAD_REAL_SLOT6";

    private static readonly bool Real = Environment.GetEnvironmentVariable(RealSwitch) is "1" or "true";
    private readonly SessionHarness _h = Real ? new(new Drivers.SkyWatcher.SkyWatcherDriverFactory()) : new();

    public void Dispose() => _h.Dispose();

    /// <summary>The times of one kind of operation, in milliseconds.</summary>
    private sealed class Latency
    {
        private readonly object _gate = new();
        private readonly List<double> _ms = [];
        public long Failures;

        public void Add(double ms)
        {
            lock (_gate) _ms.Add(ms);
        }

        public (int N, double Mean, double P50, double P95, double P99, double Max) Summary()
        {
            double[] all;
            lock (_gate) all = [.. _ms];
            if (all.Length == 0) return (0, 0, 0, 0, 0, 0);
            Array.Sort(all);
            double At(double p) => all[Math.Min(all.Length - 1, (int)(p * all.Length))];
            return (all.Length, all.Average(), At(0.5), At(0.95), At(0.99), all[^1]);
        }
    }

    private sealed class Work
    {
        public ConcurrentDictionary<string, Latency> Ops { get; } = new();
        public ConcurrentDictionary<string, long> Errors { get; } = new();

        public T Time<T>(string name, Func<T> action)
        {
            var op = Ops.GetOrAdd(name, _ => new Latency());
            var start = Stopwatch.GetTimestamp();
            try
            {
                return action();
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref op.Failures);
                Errors.AddOrUpdate($"{name}: {e.GetType().Name}: {First(e.Message)}", 1, (_, n) => n + 1);
                throw;
            }
            finally
            {
                op.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        }

        private static string First(string message) => message.Split('\n')[0] is { Length: > 90 } line ? line[..90] : message.Split('\n')[0];
    }

    private sealed record Reading(double Seconds, int Slot, LaneStatistics Express, LaneStatistics Normal, PollTiming? Poll);

    [LoadFact]
    public async Task Six_mounts_under_heavy_load_stay_connected_and_keep_time()
    {
        var length = TimeSpan.FromSeconds(
            int.TryParse(Environment.GetEnvironmentVariable("GS_LOAD_SECONDS"), out var s) && s > 0 ? s : 60);

        for (var slot = 1; slot <= Mounts; slot++) _h.Configure(slot);
        if (Real) _h.Settings.Save(RealSlot6());
        var sessions = Enumerable.Range(1, Mounts).Select(slot => _h.Session(slot)).ToArray();
        foreach (var session in sessions)
        {
            session.Connect(1);
            session.Command(layer => layer.Tracking = true);
        }

        // The server's own sampler, as the real server runs it: GC pauses and thread pool queue come from it.
        _h.Process.Reset();
        _h.Process.Start();
        var process = Process.GetCurrentProcess();
        var cpuAtStart = process.TotalProcessorTime;
        var gcAtStart = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));
        var work = new Work();
        var samples = new ConcurrentQueue<Reading>();
        var process_ = new ConcurrentQueue<(double Seconds, double CpuPercent, long WorkingSetMb, int Threads)>();
        using var stop = new CancellationTokenSource(length);
        var token = stop.Token;
        var clock = Stopwatch.StartNew();

        var tasks = new List<Task>();
        for (var i = 0; i < Mounts; i++)
        {
            var session = sessions[i];
            var seed = i + 1;
            tasks.Add(Task.Factory.StartNew(() => Guide(session, work, token), TaskCreationOptions.LongRunning));
            tasks.Add(Task.Factory.StartNew(() => Motion(session, work, token, seed), TaskCreationOptions.LongRunning));
            for (var reader = 0; reader < 2; reader++)
                tasks.Add(Task.Factory.StartNew(() => Read(session, work, token), TaskCreationOptions.LongRunning));
        }
        // GS_LOAD_ACTIONS=1: the gs.* actions are called ten times a second on each mount, as the harness will, to show
        // that reading the figures does not change what they measure.
        if (Environment.GetEnvironmentVariable("GS_LOAD_ACTIONS") == "1")
            foreach (var session in sessions)
                tasks.Add(Task.Factory.StartNew(() => CallActions(session, token), TaskCreationOptions.LongRunning));
        tasks.Add(Task.Factory.StartNew(() => Watch(sessions, clock, process, samples, process_, token),
            TaskCreationOptions.LongRunning));
        await Task.WhenAll(tasks);
        var elapsed = clock.Elapsed;

        // Let what is queued drain, so that the final figures are of a link at rest.
        foreach (var session in sessions)
        {
            session.Command(layer => layer.AbortSlew());
            session.Command(layer => layer.RightAscensionRate = 0);
        }
        await Task.Delay(1500);
        // The real mount is left stopped, not tracking.
        if (Real) sessions[5].Command(layer => layer.Tracking = false);

        var cpu = (process.TotalProcessorTime - cpuAtStart).TotalSeconds / elapsed.TotalSeconds / Environment.ProcessorCount * 100;
        var report = Report(sessions, work, samples, process_, elapsed, cpu, gcAtStart, _h.Process.Snapshot());
        output.WriteLine(report);
        var path = Save(report, samples, sessions);
        output.WriteLine("Written to " + path);

        for (var i = 0; i < Mounts; i++)
        {
            var mount = sessions[i].Mount;
            var statistics = mount.Link.Statistics;
            var name = $"GS Mount {i + 1}";
            mount.Link.State.ShouldBe(LinkState.Connected, name);
            sessions[i].IsConnected(1).ShouldBeTrue(name);
            statistics.Express.Timeouts.ShouldBe(0, name + " express timeouts");
            statistics.Normal.Timeouts.ShouldBe(0, name + " normal timeouts");
            statistics.Express.MaximumQueueWait.ShouldBeLessThan(TimeSpan.FromSeconds(1), name + " longest express wait");
        }
        work.Ops.Values.Sum(op => op.Summary().N).ShouldBeGreaterThan(Mounts * 100, "operations done");
    }

    /// <summary>A guide pulse in each direction in turn, as a guiding program sends them.</summary>
    private static void Guide(MountSession session, Work work, CancellationToken token)
    {
        var directions = Enum.GetValues<GuideDirection>();
        var n = 0;
        while (!token.IsCancellationRequested)
        {
            var direction = directions[n++ % directions.Length];
            try
            {
                work.Time("PulseGuide", () =>
                {
                    session.Command(layer => layer.PulseGuide(direction, 100 + n % 2 * 50));
                    return 0;
                });
            }
            catch (Exception)
            {
                // Counted by the timer: pulses are refused while the mount slews.
            }
            token.WaitHandle.WaitOne(250);
        }
    }

    /// <summary>Slews near where the mount is, moves an axis, changes the rate offsets and aborts.</summary>
    private static void Motion(MountSession session, Work work, CancellationToken token, int seed)
    {
        var random = new Random(seed);
        while (!token.IsCancellationRequested)
        {
            try
            {
                var at = session.Mount.State.Read().RaDec;
                var target = new EquatorialCoordinates(
                    (at.RightAscensionHours + (random.NextDouble() - 0.5) * 0.5 + 24) % 24,
                    Math.Clamp(at.DeclinationDegrees + (random.NextDouble() - 0.5) * 10, 5, 80));
                work.Time("SlewToCoordinatesAsync", () =>
                {
                    session.Command(layer => layer.SlewToCoordinatesAsync(target));
                    return 0;
                });
                var until = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 40;
                while (!token.IsCancellationRequested && Stopwatch.GetTimestamp() < until
                    && work.Time("Slewing", () => session.Mount.Layer.Slewing))
                {
                    if (random.Next(8) == 0) work.Time("AbortSlew", () => { session.Command(l => l.AbortSlew()); return 0; });
                    token.WaitHandle.WaitOne(100);
                }

                work.Time("MoveAxis", () =>
                {
                    session.Command(layer => layer.MoveAxis(Axis.Axis1, random.Next(2) == 0 ? 0.5 : -0.5));
                    return 0;
                });
                token.WaitHandle.WaitOne(500);
                work.Time("MoveAxisStop", () => { session.Command(layer => layer.MoveAxis(Axis.Axis1, 0)); return 0; });
                work.Time("RateOffset", () =>
                {
                    session.Command(layer => layer.RightAscensionRate = (random.NextDouble() - 0.5) * 0.01);
                    return 0;
                });
                work.Time("Tracking", () => { session.Command(layer => layer.Tracking = true); return 0; });
                // Tracking and guiding for a while, as a session does between slews.
                token.WaitHandle.WaitOne(random.Next(3000, 8000));
            }
            catch (Exception)
            {
                // Counted by the timer; the next round carries on.
                token.WaitHandle.WaitOne(200);
            }
        }
    }

    /// <summary>What a client reads, as often as it can: the state, then the slewing flag.</summary>
    private static void Read(MountSession session, Work work, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                work.Time("ReadState", () => session.Mount.State.Read());
                work.Time("ReadSlewing", () => session.Mount.Layer.Slewing);
            }
            catch (Exception)
            {
            }
            token.WaitHandle.WaitOne(1);
        }
    }

    /// <summary>Every two seconds, each link's figures and the process's.</summary>
    private static void Watch(MountSession[] sessions, Stopwatch clock, Process process, ConcurrentQueue<Reading> samples,
        ConcurrentQueue<(double Seconds, double CpuPercent, long WorkingSetMb, int Threads)> processFigures, CancellationToken token)
    {
        var lastCpu = process.TotalProcessorTime;
        var lastAt = clock.Elapsed;
        while (!token.WaitHandle.WaitOne(2000))
        {
            var now = clock.Elapsed;
            process.Refresh();
            var cpu = process.TotalProcessorTime;
            processFigures.Enqueue((now.TotalSeconds, (cpu - lastCpu).TotalSeconds / (now - lastAt).TotalSeconds / Environment.ProcessorCount * 100,
                process.WorkingSet64 >> 20, process.Threads.Count));
            (lastCpu, lastAt) = (cpu, now);
            foreach (var session in sessions)
            {
                try
                {
                    var mount = session.Mount;
                    var statistics = mount.Link.Statistics;
                    samples.Enqueue(new Reading(now.TotalSeconds, session.Slot, statistics.Express, statistics.Normal,
                        mount.State.Timing));
                }
                catch (Exception)
                {
                }
            }
        }
    }

    /// <summary>Slot 6 as the server has it, read from a copy so that the server's own files are not touched.</summary>
    private static Abstractions.Settings.SlotSettings RealSlot6()
    {
        var source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "GreenSwampMounts", "settings.json");
        var copy = Path.Combine(Path.GetTempPath(), "gsm-load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        try
        {
            File.Copy(source, Path.Combine(copy, "settings.json"));
            var settings = new Infrastructure.Settings.SettingsService(copy,
                [new Drivers.Simulator.SimulatorDriverFactory(), new Drivers.SkyWatcher.SkyWatcherDriverFactory()]);
            var slot = settings.GetSlot(6);
            slot.DriverId.ShouldBe("SkyWatcher", "mount 6 must be the Sky-Watcher");
            return slot with { ControlMode = Abstractions.Settings.ControlMode.Shared };
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }

    private static void CallActions(MountSession session, CancellationToken token)
    {
        var names = PerformanceFigures.ActionNames.Where(n => n != "gs.metrics.reset").ToArray();
        while (!token.IsCancellationRequested)
        {
            foreach (var name in names) session.Performance.Run(name, session.Mount);
            token.WaitHandle.WaitOne(100);
        }
    }

    private static string Ms(TimeSpan span) => span.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Report(MountSession[] sessions, Work work,
        ConcurrentQueue<Reading> samples, ConcurrentQueue<(double Seconds, double CpuPercent, long WorkingSetMb, int Threads)> processFigures,
        TimeSpan elapsed, double cpuPercent, (int, int, int) gcAtStart, Infrastructure.Diagnostics.ProcessFigures server)
    {
        var text = new StringBuilder();
        text.AppendLine($"Six-mount load test{(Real ? ", mount 6 the real Sky-Watcher" : ", all simulators")}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}, {elapsed.TotalSeconds:0} s, {Environment.ProcessorCount} logical processors");
        text.AppendLine();
        text.AppendLine("Work done, all mounts (ms)");
        text.AppendLine($"{"operation",-24}{"n",9}{"failed",8}{"mean",9}{"p50",9}{"p95",9}{"p99",9}{"max",10}");
        foreach (var (name, op) in work.Ops.OrderBy(pair => pair.Key))
        {
            var (n, mean, p50, p95, p99, max) = op.Summary();
            text.AppendLine($"{name,-24}{n,9}{op.Failures,8}{mean,9:0.00}{p50,9:0.00}{p95,9:0.00}{p99,9:0.00}{max,10:0.0}");
        }
        text.AppendLine();
        text.AppendLine("Failures by kind (refusals while slewing are expected)");
        if (work.Errors.IsEmpty) text.AppendLine("  none");
        foreach (var (kind, n) in work.Errors.OrderByDescending(pair => pair.Value).Take(15)) text.AppendLine($"  {n,6}  {kind}");

        text.AppendLine();
        text.AppendLine("Links at the end (ms; whole run)");
        text.AppendLine($"{"mount",-7}{"lane",-9}{"qwait avg",10}{"qwait max",10}{"rtt avg",9}{"rtt p95",9}{"rtt max",9}{"timeouts",9}{"retries",8}{"resyncs",8}{"late",6}");
        foreach (var session in sessions)
        {
            var statistics = session.Mount.Link.Statistics;
            foreach (var (lane, l) in new[] { ("express", statistics.Express), ("normal", statistics.Normal) })
                text.AppendLine($"{session.Slot,-7}{lane,-9}{Ms(l.AverageQueueWait),10}{Ms(l.MaximumQueueWait),10}{Ms(l.AverageRoundTrip),9}"
                    + $"{Ms(l.Percentile95RoundTrip),9}{Ms(l.MaximumRoundTrip),9}{l.Timeouts,9}{l.Retries,8}{l.Resyncs,8}{l.LateReplies,6}");
        }

        text.AppendLine();
        text.AppendLine("Guide pulse timings (ms; last 1000 pulses or 5 minutes). Limits: lock p99 2 max 20; wake p99 1 max 5; dispatch p99 5 max 20");
        text.AppendLine($"{"mount",-7}{"axis",-5}{"n",6}{"refused",8}{"lock p99",10}{"lock max",10}{"wake p99",10}{"wake max",10}{"disp p99",10}{"disp max",10}{"acc p95",9}{"acc max",9}");
        foreach (var session in sessions)
        {
            var timings = session.Mount.PulseTimings.Snapshot();
            foreach (var (axis, t) in new[] { ("RA", timings.Ra), ("Dec", timings.Dec) })
            {
                static string F(double? value) => value is { } v ? v.ToString("0.00", CultureInfo.InvariantCulture) : "-";
                text.AppendLine($"{session.Slot,-7}{axis,-5}{t.Count,6}{t.Refused,8}{F(t.LockWait?.P99),10}{F(t.LockWait?.Max),10}{F(t.Wake?.P99),10}{F(t.Wake?.Max),10}"
                    + $"{F(t.Dispatch?.P99),10}{F(t.Dispatch?.Max),10}{F(t.Accuracy?.P95),9}{F(t.Accuracy?.Max),9}");
            }
        }

        text.AppendLine();
        text.AppendLine("Polling (achieved against target interval, ms; last 5 sampled)");
        foreach (var group in samples.Where(sample => sample.Poll is not null).GroupBy(sample => sample.Slot).OrderBy(group => group.Key))
        {
            var last = group.TakeLast(5).Select(sample => sample.Poll!).ToArray();
            text.AppendLine($"  mount {group.Key}: achieved {last.Average(p => p.AchievedMs):0.0} target {last.Average(p => p.TargetMs):0.0}");
        }

        text.AppendLine();
        text.AppendLine("Process");
        var figures = processFigures.ToArray();
        text.AppendLine($"  CPU (all processors) mean {cpuPercent:0.0}%, peak sample {(figures.Length == 0 ? 0 : figures.Max(f => f.CpuPercent)):0.0}%");
        text.AppendLine($"  Working set peak {(figures.Length == 0 ? 0 : figures.Max(f => f.WorkingSetMb))} MB; threads peak {(figures.Length == 0 ? 0 : figures.Max(f => f.Threads))}");
        text.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"  Server sampler: GC pause max {server.GcPauseMsMax:0.0} ms, total {server.GcPauseMsTotal:0.0} ms; thread pool queue max {server.ThreadPoolQueueLength}; handles {server.Handles}"));
        text.AppendLine($"  Garbage collections during the run: gen0 {GC.CollectionCount(0) - gcAtStart.Item1}, gen1 {GC.CollectionCount(1) - gcAtStart.Item2}, gen2 {GC.CollectionCount(2) - gcAtStart.Item3}");
        return text.ToString();
    }

    /// <summary>Writes the report and the samples under <c>out\load</c> at the root of the repository.</summary>
    private static string Save(string report, ConcurrentQueue<Reading> samples, MountSession[] sessions)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, ".git"))) root = root.Parent;
        var folder = Path.Combine(root?.FullName ?? Path.GetTempPath(), "out", "load");
        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        File.WriteAllText(Path.Combine(folder, $"load-{stamp}.txt"), report);
        var csv = new StringBuilder("seconds,slot,express_qwait_max_ms,express_rtt_avg_ms,normal_qwait_avg_ms,normal_qwait_max_ms,normal_rtt_avg_ms,normal_rtt_p95_ms,timeouts,poll_achieved_ms,poll_target_ms\n");
        foreach (var x in samples.OrderBy(sample => sample.Seconds).ThenBy(sample => sample.Slot))
            csv.AppendLine(string.Join(',', x.Seconds.ToString("0.0", CultureInfo.InvariantCulture), x.Slot, Ms(x.Express.MaximumQueueWait),
                Ms(x.Express.AverageRoundTrip), Ms(x.Normal.AverageQueueWait), Ms(x.Normal.MaximumQueueWait), Ms(x.Normal.AverageRoundTrip),
                Ms(x.Normal.Percentile95RoundTrip), x.Express.Timeouts + x.Normal.Timeouts,
                x.Poll?.AchievedMs.ToString("0.0", CultureInfo.InvariantCulture), x.Poll?.TargetMs.ToString("0.0", CultureInfo.InvariantCulture)));
        File.WriteAllText(Path.Combine(folder, $"load-{stamp}.csv"), csv.ToString());
        // The pulse spans of each axis at the end, one row each, for the harness to read.
        var pulses = new StringBuilder("slot,axis,count,refused,lock_p50,lock_p95,lock_p99,lock_max,wake_p50,wake_p95,wake_p99,wake_max,dispatch_p50,dispatch_p95,dispatch_p99,dispatch_max,accuracy_p95,accuracy_max\n");
        foreach (var session in sessions)
        {
            var timings = session.Mount.PulseTimings.Snapshot();
            foreach (var (axis, t) in new[] { ("ra", timings.Ra), ("dec", timings.Dec) })
            {
                static string N(double? value) => value?.ToString("0.000", CultureInfo.InvariantCulture) ?? "";
                static string[] Span(Infrastructure.Pulse.SpanFigures? f) => [N(f?.P50), N(f?.P95), N(f?.P99), N(f?.Max)];
                pulses.AppendLine(string.Join(',', [session.Slot.ToString(CultureInfo.InvariantCulture), axis,
                    t.Count.ToString(CultureInfo.InvariantCulture), t.Refused.ToString(CultureInfo.InvariantCulture),
                    .. Span(t.LockWait), .. Span(t.Wake), .. Span(t.Dispatch), N(t.Accuracy?.P95), N(t.Accuracy?.Max)]));
            }
        }
        File.WriteAllText(Path.Combine(folder, $"load-{stamp}-pulses.csv"), pulses.ToString());
        return folder;
    }
}
