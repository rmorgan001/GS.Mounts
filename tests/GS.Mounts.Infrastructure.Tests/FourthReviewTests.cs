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
using System.Diagnostics;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Tests.Fakes;
using GS.Mounts.Infrastructure.Timing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Faults found by the review of the whole codebase.</summary>
public sealed class FourthReviewTests
{
    // ---- 17: timer handles -----------------------------------------------------------------------------

    [Fact]
    public void Threads_that_have_ended_leave_no_timers_behind()
    {
        using var clock = new MountClock();
        using var waiter = new HighResolutionWaiter(clock);

        for (var i = 0; i < 20; i++)
        {
            var thread = new Thread(() => waiter.WaitUntil(
                clock.GetTimestamp() + clock.TimestampFrequency / 500, CancellationToken.None));
            thread.Start();
            thread.Join();
        }

        waiter.Timers.ShouldBe(1);
    }

    // ---- 19: what was only traced ----------------------------------------------------------------------

    private sealed class Recorder : IMonitor
    {
        public List<(MonitorType Type, string Message)> Lines { get; } = [];
        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => true;
        void IMonitor.Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            string method) => Lines.Add((type, message));
        public void Pulse(PulseEntry pulse) { }
    }

    [Fact]
    public void Traced_errors_and_warnings_reach_the_monitor_once_in_a_while()
    {
        var monitor = new Recorder();
        var clock = new FakeClock();
        var listener = new MonitorTraceListener(monitor, clock);
        var source = new TraceSource("test", SourceLevels.All);
        source.Listeners.Clear();
        source.Listeners.Add(listener);

        for (var i = 0; i < 50; i++) source.TraceEvent(TraceEventType.Warning, 0, "A poll failed: {0}", "no reply");
        source.TraceEvent(TraceEventType.Error, 0, "Stopping {0}: {1}", "Axis1", "refused");
        source.TraceEvent(TraceEventType.Information, 0, "nothing to see");
        // The monitor's own failures would come straight back to it.
        source.TraceEvent(TraceEventType.Error, 0, "Monitor: {0}", "disk full");

        monitor.Lines.ShouldBe(
        [
            (MonitorType.Warning, "A poll failed: no reply"),
            (MonitorType.Error, "Stopping Axis1: refused")
        ]);
        clock.Advance(TimeSpan.FromMinutes(2));
        source.TraceEvent(TraceEventType.Warning, 0, "A poll failed: {0}", "no reply");
        monitor.Lines.Count.ShouldBe(3);
    }
}
