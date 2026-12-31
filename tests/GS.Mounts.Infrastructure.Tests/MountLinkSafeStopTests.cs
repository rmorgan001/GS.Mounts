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
using System.Text;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>
/// What a failing link does to be sure that the mount is at rest. The mount here answers at once or not at all, and the
/// link's clock runs only while the link listens for an answer: a link whose thread a busy computer keeps from running
/// for longer than a reply is waited for does not find a reply that has come to be late, nor a silence to be shorter.
/// </summary>
public sealed class MountLinkSafeStopTests : IDisposable
{
    /// <summary>A mount that answers by rule; null is silence. Listening to it is what makes the clock run.</summary>
    private sealed class Answering(FakeClock clock) : ITransport
    {
        private readonly ConcurrentQueue<byte> _out = new();
        public ConcurrentQueue<(int Open, string Text)> Written { get; } = new();
        public volatile int Opens;
        public required Func<string, int, string?> Answer { get; set; }
        public bool IsOpen { get; private set; }
        public string Description => "answering";
        public string? ExclusiveKey => null;
        public int BytesToRead => _out.Count;
        public void Open() { Opens++; IsOpen = true; }
        public void Close() { IsOpen = false; _out.Clear(); }
        public void Dispose() => Close();
        public void DiscardInput() => _out.Clear();

        public void Write(ReadOnlySpan<byte> data)
        {
            var text = Encoding.ASCII.GetString(data).TrimEnd('\r');
            Written.Enqueue((Opens, text));
            if (Answer(text, Opens) is { } reply) Reply(reply);
        }

        public void Reply(string reply)
        {
            foreach (var b in Encoding.ASCII.GetBytes(reply + "\r")) _out.Enqueue(b);
        }

        public int Read(Span<byte> buffer, TimeSpan timeout)
        {
            // A silence lasts as long as it is listened for, and counts for no more than was asked.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (_out.IsEmpty && watch.Elapsed < timeout) Thread.Sleep(1);
            var listened = watch.Elapsed;
            clock.Advance(listened < timeout ? listened : timeout);
            var count = 0;
            while (count < buffer.Length && _out.TryDequeue(out var b)) buffer[count++] = b;
            return count;
        }
    }

    private const string AtRest = "=000000";
    private const string Running = "=000001";

    private sealed class Safety(Func<string, RequestKind, MountRequest> request) : IStopSafety
    {
        public IReadOnlyList<MountRequest> BuildRestCheck() => [request("rest", RequestKind.Query)];
        public bool IsAtRest(IReadOnlyList<MountResponse> responses) => LinkHarness.Text(responses[0]) == "000000";
        public IReadOnlyList<MountRequest> BuildMountCheck() => [request("mount", RequestKind.Query)];
        public string? MountLost(IReadOnlyList<MountResponse> responses) =>
            LinkHarness.Text(responses[0]) == "FFFFFF" ? "the mount lost power" : null;
    }

    private readonly FakeClock _clock = new();
    private readonly RecordingLog _log = new();
    private readonly ConcurrentQueue<bool> _unconfirmed = new();
    private readonly ConcurrentQueue<Thread> _summarised = new();
    private Answering _mount = null!;
    private MountLink _link = null!;
    private bool _summaries;
    // How long a link being closed waits for a recovery under way; the link's own unless a test says.
    private TimeSpan _longestRecovery = new MountLinkOptions().LongestRecovery;
    private long _seq;

    private MountRequest Request(string text, RequestKind kind, Lane lane = Lane.Express, int firstByteMs = 30,
        int retries = 2) =>
        new(Interlocked.Increment(ref _seq), lane, Encoding.ASCII.GetBytes(text + "\r"),
            new ResponseSpec("=!"u8.ToArray(), (byte)'\r', 6, "0123456789ABCDEF", (byte)'!'),
            new RetryPolicy(retries), TimeSpan.FromMilliseconds(firstByteMs), TimeSpan.FromMilliseconds(10), kind);

    private MountLink Link(Func<string, int, string?> answer, bool safety = true)
    {
        _mount = new Answering(_clock) { Answer = answer };
        var options = new MountLinkOptions
        {
            DegradedAfter = 1, FaultAfter = 1, ReopenDelay = TimeSpan.FromMilliseconds(5),
            SafeStopDelays = [TimeSpan.Zero, TimeSpan.FromMilliseconds(5), TimeSpan.FromMilliseconds(5)],
            // No wait between the rounds, which the clock here would not see pass: each still listens for its answers.
            UnconfirmedStopInterval = TimeSpan.Zero,
            LongestRecovery = _longestRecovery,
            EmergencyStop = () => _link.Submit(Request("stop", RequestKind.Stop)),
            Safety = safety ? new Safety((t, k) => Request(t, k)) : null,
            // For the test that asks for it: which thread each summary was made on. The interval never comes round on
            // the clock here, so the link makes one only as it recovers and as it is closed.
            SummaryInterval = _summaries ? TimeSpan.FromDays(1) : null,
            SummaryExtra = _summaries ? () => { _summarised.Enqueue(Thread.CurrentThread); return null; } : null
        };
        _link = new MountLink(1, _mount, _clock, _log, new TransportClaims(), options);
        _link.StopConfirmationChanged += (_, doubt) => _unconfirmed.Enqueue(doubt);
        _link.Start();
        return _link;
    }

    private void Break() => _link.Submit(Request("break", RequestKind.Poll, Lane.Normal, retries: 0));

    private string[] Written(int open) => [.. _mount.Written.Where(w => w.Open == open).Select(w => w.Text)];

    // What is waited for comes in a moment. The limit is for a test that has failed, and is long so that a busy
    // computer is not taken for one.
    private static void Wait(Func<bool> condition) =>
        SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(30)).ShouldBeTrue();

    public void Dispose() => _link.Dispose();

    [Fact]
    public void Recovery_has_the_mount_confirm_it_is_at_rest_before_and_after_the_line_is_reopened()
    {
        Link((command, _) => command switch { "stop" or "mount" or "rest" => AtRest, _ => null });

        Break();

        Wait(() => _mount.Opens == 2 && _link.State == LinkState.Connected);
        Written(1).ShouldBe(["break", "stop", "rest"]);
        Written(2).ShouldBe(["stop", "rest", "mount"]);
        _unconfirmed.ShouldBeEmpty();
    }

    [Fact]
    public void An_axis_still_running_is_stopped_again_in_further_rounds()
    {
        var asked = 0;
        Link((command, _) => command == "rest" ? ++asked < 3 ? Running : AtRest : command == "break" ? null : AtRest);

        Break();

        Wait(() => _mount.Opens == 2 && _link.State == LinkState.Connected);
        Written(1).ShouldBe(["break", "stop", "rest", "stop", "rest", "stop", "rest"]);
    }

    [Fact]
    public void A_stop_that_gets_through_only_after_the_reopen_is_confirmed_there()
    {
        Link((command, open) => open == 1 ? null : AtRest);

        Break();

        Wait(() => _mount.Opens == 2 && _link.State == LinkState.Connected);
        // Every round on the first line, none of them retried by itself.
        Written(1).Count(c => c == "stop").ShouldBe(3);
        _unconfirmed.ShouldBeEmpty();
    }

    [Fact]
    public void A_mount_that_lost_power_is_given_up_after_it_is_stopped()
    {
        Link((command, _) => command switch { "mount" => "=FFFFFF", "break" => null, _ => AtRest });

        Break();

        Wait(() => _link.State == LinkState.Disconnected);
        _mount.Opens.ShouldBe(2);
        _log.Entries.Where(e => e.Event == LinkEvent.ReopenFailed)
            .Select(e => Encoding.UTF8.GetString(e.Bytes)).ShouldContain(m => m.Contains("lost power"));
        _unconfirmed.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_mount_that_never_confirms_is_not_given_up_and_goes_on_being_told_to_stop()
    {
        var back = false;
        Link((command, _) => Volatile.Read(ref back) ? AtRest : null);

        Break();

        Wait(() => _unconfirmed.Count == 1);
        _unconfirmed.ShouldBe([true]);
        _link.State.ShouldBe(LinkState.SerialFault);
        // Three rounds on the open line and two on each of the three reopened ones.
        _mount.Written.Count(w => w.Open <= 4 && w.Text == "stop").ShouldBeGreaterThanOrEqualTo(9);
        var sent = _mount.Written.Count(w => w.Text == "stop");
        Wait(() => _mount.Written.Count(w => w.Text == "stop") >= sent + 3);
        var question = Request("question", RequestKind.Query, Lane.Normal);
        _link.Submit(question);
        Wait(() => question.Done.Task.IsCompleted);

        Volatile.Write(ref back, true);

        Wait(() => _link.State == LinkState.Disconnected);
        _unconfirmed.ShouldBe([true, false]);
        // What failed first may be long over, and is not told as though it were so now.
        _log.Entries.Where(e => e.Event == LinkEvent.ReopenFailed).Select(e => Encoding.UTF8.GetString(e.Bytes))
            .ShouldHaveSingleItem().ShouldMatch(@"^Gave up the connection: .+, \d+ s ago\. The mount has answered since");
    }

    [Fact]
    public void A_link_still_trying_to_stop_can_be_closed()
    {
        _summaries = true;
        // A close that waited for the mount to be stopped would wait as long as a recovery is waited for. That is an
        // hour here, so that which of the two happened shows in whether the close ends at all, and not in how long
        // it took: half a minute, the link's own wait, is no longer than a busy computer may take over the close.
        _longestRecovery = TimeSpan.FromHours(1);
        var stopped = false;
        Link((_, _) => Volatile.Read(ref stopped) ? AtRest : null);
        Break();
        Wait(() => _unconfirmed.Count == 1);
        var closing = new Thread(_link.Dispose) { IsBackground = true, Name = "Closing" };
        try
        {
            closing.Start();

            // The limit is for a close that waits for the mount, and is long so that a busy computer is not taken
            // for one.
            closing.Join(TimeSpan.FromSeconds(30)).ShouldBeTrue("the close waited for a mount that is not stopping");
            _link.State.ShouldBe(LinkState.Disconnected);
            // A link that had not ended goes on opening the line and sending its stops, round after round. A link
            // being closed makes its last summary, on the thread that closes it, only when its own thread has ended:
            // so that summary shows there is nothing left to send anything, which no wait of a length would show.
            _summarised.ShouldContain(closing);
        }
        finally
        {
            // A close that does wait is let go, here and when the test is cleared up: the mount stops, which ends the
            // recovery it waits for.
            Volatile.Write(ref stopped, true);
        }
    }

    [Fact]
    public async Task A_stop_does_not_wait_for_a_poll_whose_reply_is_late()
    {
        Link((command, _) => command == "stop" ? AtRest : null, safety: false);
        // A reply so late that the stop can only finish in time by not waiting for it: the poll would be waited for
        // ten minutes, and the stop must be done within the half minute given, however busy the computer is.
        var poll = Request("poll", RequestKind.Poll, Lane.Normal, firstByteMs: 600000, retries: 0);
        _link.Submit(poll);
        Wait(() => !_mount.Written.IsEmpty);

        var stop = Request("stop", RequestKind.Stop);
        _link.Submit(stop);

        // Not Task.WaitAsync: its timer can be handled before the answer is when the thread pool is busy.
        Wait(() => stop.Done.Task.IsCompleted);
        (await stop.Done.Task).IsOk.ShouldBeTrue();
        (await poll.Done.Task).IsOk.ShouldBeFalse();
        _link.State.ShouldBe(LinkState.Connected);
    }

    [Fact]
    public async Task A_question_cut_short_by_a_stop_is_asked_again_after_it()
    {
        var asked = 0;
        Link((command, _) => command == "stop" ? AtRest : ++asked == 1 ? null : "=123456", safety: false);
        // Waited for ten minutes if it is not cut short: the stop is sent while it waits, however long the computer
        // takes to get round to sending it.
        var question = Request("question", RequestKind.Query, Lane.Normal, firstByteMs: 600000, retries: 0);
        _link.Submit(question);
        Wait(() => !_mount.Written.IsEmpty);

        _link.Submit(Request("stop", RequestKind.Stop));

        // Not Task.WaitAsync: its timer can be handled before the answer is when the thread pool is busy. A question
        // not cut short for the stop is not answered within the wait.
        Wait(() => question.Done.Task.IsCompleted);
        LinkHarness.Text(await question.Done.Task).ShouldBe("123456");
        _mount.Written.Select(w => w.Text).ShouldBe(["question", "stop", "question"]);
    }

    [Fact]
    public void A_command_that_changes_the_mount_is_waited_for_whatever_is_to_be_stopped()
    {
        // Timed from the moment the set is written, which is when its wait begins: a busy computer that is slow to
        // notice the write cannot make the stop seem to have come sooner than the set's wait allowed.
        var written = new System.Diagnostics.Stopwatch();
        Link((command, _) =>
        {
            if (command == "set") written.Start();
            return command == "stop" ? AtRest : null;
        }, safety: false);
        var set = Request("set", RequestKind.Set, Lane.Normal, firstByteMs: 300, retries: 0);
        _link.Submit(set);
        Wait(() => !_mount.Written.IsEmpty);
        var stop = Request("stop", RequestKind.Stop);

        _link.Submit(stop);
        Wait(() => stop.Done.Task.IsCompleted);

        written.IsRunning.ShouldBeTrue("the set was never written, so its wait was never timed");
        // The set's wait is 300 ms; a little is allowed for the timer's coarseness.
        written.Elapsed.ShouldBeGreaterThan(TimeSpan.FromMilliseconds(250));
    }
}
