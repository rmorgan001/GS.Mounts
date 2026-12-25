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
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Tests.Fakes;

/// <summary>Advances the fake clock to the target at once, or parks the caller while <see cref="Hold"/>.</summary>
public sealed class FakeWaiter(FakeClock clock) : IHighResolutionWaiter
{
    public ManualResetEventSlim Release { get; } = new(true);
    public ManualResetEventSlim Waiting { get; } = new();
    public ConcurrentQueue<long> Targets { get; } = new();

    public void Hold() => Release.Reset();

    public bool WaitUntil(long targetTimestamp, CancellationToken cancellationToken)
    {
        Targets.Enqueue(targetTimestamp);
        Waiting.Set();
        // A held wait is ended by the test or by the cancelling: the limit is only for a test that has failed.
        try { Release.Wait(TimeSpan.FromSeconds(30), cancellationToken); }
        catch (OperationCanceledException) { return false; }
        var now = clock.GetTimestamp();
        if (targetTimestamp > now) clock.Advance(clock.GetElapsedTime(now, targetTimestamp));
        return true;
    }
}

/// <summary>A driver and link in one: records pulse commands and completes them with chosen results.</summary>
public sealed class FakePulseMount(FakeClock clock) : IAxisMountDriver, IMountLink
{
    private long _seq;

    public ConcurrentQueue<string> Calls { get; } = new();

    /// <summary>Results for successive requests; Ok when empty.</summary>
    public ConcurrentQueue<ReplyStatus> Results { get; } = new();

    public ConcurrentQueue<long> Reservations { get; } = new();
    public int OpenReservations;

    private IReadOnlyList<MountRequest> Send(string command)
    {
        Calls.Enqueue(command);
        var request = new MountRequest(Interlocked.Increment(ref _seq), Lane.Express, Encoding.ASCII.GetBytes(command),
            new ResponseSpec("="u8.ToArray(), 13), RetryPolicy.None, TimeSpan.FromSeconds(1),
            TimeSpan.FromMilliseconds(20), RequestKind.Pulse);
        request.QueuedTicks = request.SendStartTicks = request.SendEndTicks = clock.GetTimestamp();
        var status = Results.TryDequeue(out var next) ? next : ReplyStatus.Ok;
        request.Done.SetResult(new MountResponse(request.Seq, status, [],
            status == ReplyStatus.DeviceError ? "the mount said no" : null));
        return [request];
    }

    /// <summary>Whether successive starts and restores throw before sending, as when the axis cannot be brought to rest.</summary>
    public ConcurrentQueue<bool> Throws { get; } = new();

    /// <summary>The next start fails on the first of two commands, and returns the other, which times it, first.</summary>
    public bool StartRefusedInOrderSent { get; set; }

    public IReadOnlyList<MountRequest> PulseStart(Axis axis, double guideRate)
    {
        if (!StartRefusedInOrderSent) return Pulse($"start {axis} {guideRate}");
        StartRefusedInOrderSent = false;
        Results.Enqueue(ReplyStatus.DeviceError);
        Results.Enqueue(ReplyStatus.NoReply);
        var sent = Send("mode");
        var timing = Send("go");
        return [.. timing, .. sent];
    }
    public IReadOnlyList<MountRequest> PulseRestore(Axis axis, double rate) => Pulse($"restore {axis} {rate}");

    private IReadOnlyList<MountRequest> Pulse(string command)
    {
        if (!Throws.TryDequeue(out var fails) || !fails) return Send(command);
        Calls.Enqueue(command);
        throw new MountException("The axis did not stop for a pulse", ReplyStatus.NoReply);
    }
    public void Stop(Axis axis, bool instant) => Calls.Enqueue($"stop {axis}");

    public IDisposable ReserveExpress(long dueTimestamp)
    {
        Reservations.Enqueue(dueTimestamp);
        Interlocked.Increment(ref OpenReservations);
        return new Release(this);
    }

    private sealed class Release(FakePulseMount mount) : IDisposable
    {
        public void Dispose() => Interlocked.Decrement(ref mount.OpenReservations);
    }

    // Not used by the pulse worker.
    public void EmergencyStopAll() => throw new NotSupportedException();
    public long StepsPerRevolution(Axis axis) => throw new NotSupportedException();
    public void SetAxisRate(Axis axis, double degreesPerSecond) => throw new NotSupportedException();
    public void MoveSteps(Axis axis, long steps) => throw new NotSupportedException();
    public void GoToSteps(Axis axis, long target) => throw new NotSupportedException();
    public void SetAxisPosition(Axis axis, long steps) => throw new NotSupportedException();
    public AxisStatus GetAxisStatus(Axis axis) => throw new NotSupportedException();
    public MountMetadata Metadata => throw new NotSupportedException();
    public DriverCapabilities Capabilities => throw new NotSupportedException();
    public object? Extension => null;
    public AlignmentMode Alignment => throw new NotSupportedException();
    public void Attach(IMountLink link, SlotSettings settings, IMountClock mountClock) => throw new NotSupportedException();
    public void Initialize(CancellationToken cancellationToken) => throw new NotSupportedException();
    public IReadOnlyList<MountRequest> BuildPoll() => throw new NotSupportedException();
    public PollResult ParsePoll(IReadOnlyList<MountResponse> responses) => throw new NotSupportedException();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public LinkState State => LinkState.Connected;
    public LinkStatistics Statistics => throw new NotSupportedException();
    public void Submit(MountRequest request) => throw new NotSupportedException();
    public void SubmitGroup(IReadOnlyList<MountRequest> requests) => throw new NotSupportedException();
    public void EmergencyShutdown(Action submitStops, TimeSpan deadline) => throw new NotSupportedException();
}