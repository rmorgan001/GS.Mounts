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
using GS.Mounts.Infrastructure.Diagnostics;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The figures kept of the server process.</summary>
public sealed class ProcessSamplerTests
{
    private readonly FakeClock _clock = new();
    private ProcessReading _reading = new(TimeSpan.Zero, 100 << 20, 90 << 20, 40, 600, TimeSpan.Zero, TimeSpan.Zero, 0, 0);

    private ProcessSampler Make(Action<string>? summary = null, int cores = 4) =>
        new(_clock, () => _reading, cores, summary);

    private void Pass(double seconds, double cpuSeconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        _reading = _reading with { CpuTime = _reading.CpuTime + TimeSpan.FromSeconds(cpuSeconds) };
    }

    [Fact]
    public void Cpu_is_the_process_time_over_the_wall_time_and_the_cores()
    {
        using var sampler = Make(cores: 4);

        Pass(10, 2);
        sampler.Sample();

        sampler.Snapshot().CpuPercent.ShouldBe(5.0, 1e-6);
    }

    [Fact]
    public void Memory_threads_and_handles_are_the_latest()
    {
        using var sampler = Make();
        _reading = _reading with { WorkingSetBytes = 182L << 20, PrivateBytes = 150L << 20, Threads = 41, Handles = 612 };

        sampler.Sample();

        var figures = sampler.Snapshot();
        (figures.WorkingSetMb, figures.PrivateMb, figures.Threads, figures.Handles).ShouldBe((182.0, 150.0, 41, 612));
    }

    [Fact]
    public void The_gc_pause_is_the_largest_seen_and_the_total_and_gen2_are_changes()
    {
        using var sampler = Make();

        _reading = _reading with { LastGcPause = TimeSpan.FromMilliseconds(1.8), TotalGcPause = TimeSpan.FromMilliseconds(5), Gen2Collections = 1, GcIndex = 1 };
        sampler.Sample();
        _reading = _reading with { LastGcPause = TimeSpan.FromMilliseconds(0.4), TotalGcPause = TimeSpan.FromMilliseconds(9), Gen2Collections = 3, GcIndex = 2 };
        sampler.Sample();

        var figures = sampler.Snapshot();
        (figures.GcPauseMsMax, figures.GcPauseMsTotal, figures.Gen2Collections).ShouldBe((1.8, 9.0, 3));
    }

    [Fact]
    public void The_thread_pool_queue_is_the_most_seen()
    {
        using var sampler = Make();

        _reading = _reading with { PendingWorkItems = 7 };
        sampler.Sample();
        _reading = _reading with { PendingWorkItems = 2 };
        sampler.Sample();

        sampler.Snapshot().ThreadPoolQueueLength.ShouldBe(7);
    }

    [Fact]
    public void Reset_starts_the_figures_again_but_not_the_uptime()
    {
        using var sampler = Make();
        Pass(30, 10);
        _reading = _reading with { LastGcPause = TimeSpan.FromMilliseconds(9), TotalGcPause = TimeSpan.FromMilliseconds(20), Gen2Collections = 5, PendingWorkItems = 8, GcIndex = 4 };
        sampler.Sample();

        sampler.Reset();
        Pass(10, 0);
        sampler.Sample();

        var figures = sampler.Snapshot();
        (figures.CpuPercent, figures.GcPauseMsMax, figures.GcPauseMsTotal, figures.Gen2Collections)
            .ShouldBe((0.0, 0.0, 0.0, 0));
        figures.UptimeSeconds.ShouldBe(40, 1e-6);
    }

    [Fact]
    public void The_summary_line_has_the_spec_figures()
    {
        using var sampler = Make(cores: 1);
        _reading = _reading with { WorkingSetBytes = 182L << 20, Threads = 41, Handles = 612, LastGcPause = TimeSpan.FromMilliseconds(1.8), GcIndex = 1 };
        Pass(100, 6.2);
        sampler.Sample();

        sampler.Summary().ShouldBe("process|cpu=6.2%|ws=182MB|gcPauseMax=1.8ms|tpQueueMax=0|threads=41|handles=612");
    }

    [Fact]
    public void The_line_is_written_once_a_minute_not_each_sample()
    {
        var lines = new List<string>();
        using var sampler = Make(lines.Add);

        for (var i = 0; i < 130; i++)
        {
            Pass(1, 0.1);
            sampler.Sample();
        }

        lines.Count.ShouldBe(2);
        lines[0].ShouldStartWith("process|cpu=");
    }

    [Fact]
    public void The_real_process_can_be_read_and_sampled_on_its_own_thread()
    {
        var reading = ProcessSampler.Read();
        reading.WorkingSetBytes.ShouldBeGreaterThan(0);
        reading.Threads.ShouldBeGreaterThan(0);

        // The sampler reads once as it is made, on this thread: any reading after that is its own thread's.
        var readings = 0;
        using var real = new ProcessSampler(
            _clock, () => { Interlocked.Increment(ref readings); return ProcessSampler.Read(); },
            Environment.ProcessorCount, interval: TimeSpan.FromMilliseconds(10));
        Volatile.Read(ref readings).ShouldBe(1);
        real.Start();

        // Its thread reads when the computer lets it run: that is waited for, and not a length of time.
        SpinWait.SpinUntil(() => Volatile.Read(ref readings) > 1, TimeSpan.FromSeconds(30))
            .ShouldBeTrue("the sampler's own thread took no reading");
        real.Snapshot().WorkingSetMb.ShouldBeGreaterThan(0);
    }
}
