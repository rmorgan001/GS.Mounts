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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Logging;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Faults found by the second review of the whole codebase.</summary>
public sealed class FifthReviewTests
{
    private const string Ok = "=000000\r";

    // What is waited for comes in a moment. The limit is for a test that has failed, and is long so that a busy
    // computer is not taken for one.
    private static void Wait(Func<bool> until) =>
        SpinWait.SpinUntil(until, TimeSpan.FromSeconds(30)).ShouldBeTrue("not reached");

    private static MountRequest Stop(LinkHarness h) => h.Request("stop\r", RequestKind.Stop, lane: Lane.Express);

    private static LinkHarness Faulting()
    {
        LinkHarness? harness = null;
        var options = new MountLinkOptions
        {
            DegradedAfter = 1, FaultAfter = 1,
            EmergencyStop = () => harness!.Link.Submit(Stop(harness))
        };
        return harness = new LinkHarness(options);
    }

    // ---- 1: leaving while the link recovers ------------------------------------------------------------

    // Teardown and suspend ask a question to learn that the stops have gone.
    [Fact]
    public void A_question_asked_during_recovery_is_answered_once_the_stops_have_gone()
    {
        using var h = Faulting();
        h.Transport.Expect("j\r");
        var held = h.Transport.ExpectHeld("stop\r");
        h.Transport.Expect("stop\r", (1, Ok));
        h.Transport.Expect("q\r", (1, Ok));
        h.Link.Submit(h.Request("j\r", RequestKind.Poll));
        Wait(() => h.Link.State == LinkState.SerialFault && h.Transport.Written.Count == 2);
        var question = h.Request("q\r");

        h.Link.Submit(question);

        question.Done.Task.IsCompleted.ShouldBeFalse();
        held.Set();
        LinkHarness.Result(question).IsOk.ShouldBeTrue();
        h.Transport.Written.ShouldBe(["j\r", "stop\r", "stop\r", "q\r"]);
    }

    [Fact]
    public void Closing_during_recovery_still_stops_the_mount_over_the_reopened_line()
    {
        var h = Faulting();
        h.Transport.Expect("j\r");
        var held = h.Transport.ExpectHeld("stop\r");
        h.Transport.Expect("stop\r", (1, Ok));
        h.Link.Submit(h.Request("j\r", RequestKind.Poll));
        Wait(() => h.Link.State == LinkState.SerialFault && h.Transport.Written.Count == 2);

        Exception? failed = null;
        var closing = new Thread(() =>
        {
            try { h.Link.Dispose(); }
            catch (Exception e) { failed = e; }
        });
        closing.Start();
        // The recovery is let go on when the close is seen to be waiting, and not after a time: a close that had not
        // begun by then would find the recovery over, and nothing of closing during one would have been tried.
        SpinWait.SpinUntil(
            () => (closing.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0 || !closing.IsAlive,
            TimeSpan.FromSeconds(30));
        var waited = closing.IsAlive;
        held.Set();
        closing.Join(TimeSpan.FromSeconds(60)).ShouldBeTrue("the link did not close");

        waited.ShouldBeTrue("the close did not wait for the recovery");
        failed.ShouldBeNull();
        h.Transport.Written.ShouldBe(["j\r", "stop\r", "stop\r"]);
        h.Transport.Opens.ShouldBe(2);
        h.Dispose();
    }

    // ---- 13: the same failure, differently numbered ----------------------------------------------------

    private sealed class Recorder : IMonitor
    {
        public List<string> Lines { get; } = [];
        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => true;
        void IMonitor.Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            string method) => Lines.Add(message);
        public void Pulse(PulseEntry pulse) { }
    }

    [Fact]
    public void A_failure_that_differs_only_in_its_request_number_is_passed_on_once()
    {
        var monitor = new Recorder();
        var listener = new MonitorTraceListener(monitor, new FakeClock());
        var source = new TraceSource("test", SourceLevels.All);
        source.Listeners.Clear();
        source.Listeners.Add(listener);

        for (var i = 100; i < 150; i++)
            source.TraceEvent(TraceEventType.Error, 0, "Confirming that {0} stopped: {1}", "Axis1",
                $"Request {i} failed: NoReply");
        source.TraceEvent(TraceEventType.Error, 0, "Confirming that {0} stopped: {1}", "Axis2",
            "Request 151 failed: NoReply");

        monitor.Lines.ShouldBe(
        [
            "Confirming that Axis1 stopped: Request 100 failed: NoReply",
            "Confirming that Axis2 stopped: Request 151 failed: NoReply"
        ]);
    }
}
