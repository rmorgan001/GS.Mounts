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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;
using static GS.Mounts.Drivers.Tests.FailingLogTests;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// Whoever listens to the layer may fail. What the layer must do next is done all the same: the motion is ended, the
/// limits are watched, and the park that a limit asked for is made.
/// </summary>
public sealed class FailingListenerTests
{
    private const string Broken = "The listener failed";
    private const string DidNotStop = "The axes did not stop";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly LimitPark Safe = new("Safe", new AxisPosition(90, 60));

    private static LayerHarness ParkingAtSafe() =>
        German(o => o with { MeridianAction = LimitAction.Park, MeridianPark = Safe });

    // One look for the limits, from a position a poll has measured or from one the layer reads for itself. True if
    // what the listener threw came out of it, as the poll loop must see it.
    private static bool LookThrows(LayerHarness h, bool polled)
    {
        var sent = h.Clock.GetTimestamp();
        try
        {
            if (polled) h.Layer.Update(h.Position(), sent);
            else h.Layer.Update();
            return false;
        }
        catch (IOException e)
        {
            e.Message.ShouldBe(Broken);
            return true;
        }
    }

    // Past the limit already, and tracking: the first look doubts what it reads and the second stops the mount.
    private static bool TrackUntilStopped(LayerHarness h, bool polled)
    {
        Stand(h, Up(h, 12.5 / 15));
        var threw = false;
        for (var look = 0; look < 6 && h.Faults.Count == 0; look++)
        {
            h.Clock.Advance(0.5);
            threw = LookThrows(h, polled);
        }
        return threw;
    }

    // The mount's own log, of what the layer has dropped. It may be written from any thread.
    private static ConcurrentQueue<LayerNote> DroppedBy(LayerHarness h)
    {
        var dropped = new ConcurrentQueue<LayerNote>();
        h.Layer.Noted += (_, note) =>
        {
            if (note.Method == "ListenerFailed") dropped.Enqueue(note);
        };
        return dropped;
    }

    private static string DroppedLine(string what) =>
        $"A listener told of {what} failed; the mount went on without it: IOException: {Broken}";

    // The park runs on threads of its own and moves the same clock, so no time is let pass here.
    private static void IsParkedAtSafe(LayerHarness h)
    {
        h.Layer.LimitParksAsked.ShouldBe(1, "the park was never asked for");
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == 1, Limit).ShouldBeTrue("the park was not settled");
        h.WaitWhileSlewing();
        h.Layer.AtPark.ShouldBeTrue();
        var at = h.Position();
        at.Axis1Degrees.ShouldBe(Safe.Position.Axis1Degrees, 0.01);
        at.Axis2Degrees.ShouldBe(Safe.Position.Axis2Degrees, 0.01);
        h.Clock.Advance(60);
        h.Position().ShouldBe(at);
    }

    [Fact]
    public void A_slew_that_misses_is_over_and_a_limit_passed_afterwards_still_stops_the_mount()
    {
        using var h = German();
        MissEverySlew(h);
        var told = 0;
        h.Layer.SlewFailed += (_, _) =>
        {
            Interlocked.Increment(ref told);
            throw new IOException(Broken);
        };
        h.Layer.Tracking = true;

        var slew = h.Layer.SlewToCoordinatesAsync(h.At(1, 20));
        SpinWait.SpinUntil(() => slew.IsCompleted, Limit).ShouldBeTrue("the slew did not end");

        Volatile.Read(ref told).ShouldBe(1);
        (h.Layer.Slewing, h.Layer.Tracking).ShouldBe((false, true));
        h.Layer.LastError.ShouldBeOfType<SlewException>().Reason.ShouldBe(SlewFailure.Missed);
        // Seen where it was seen before, by whoever waits for the slew.
        slew.Exception!.InnerException.ShouldBeOfType<IOException>().Message.ShouldBe(Broken);
        h.Layer.ReSyncToPark(Up(h, 12.5 / 15));
        var sent = h.Link.SentSoFar().Length;
        for (var poll = 0; poll < 6; poll++) Poll(h);
        IsStopped(h, sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_notice_that_fails_does_not_keep_a_mount_from_its_park_at_a_limit(bool polled)
    {
        using var h = ParkingAtSafe();
        var parking = new ConcurrentQueue<string>();
        h.Layer.ParkingAtLimit += (_, park) => parking.Enqueue(park.Name);
        // What had been sent as the limit was told of: the stop comes before anyone hears of it.
        string[] sent = [];
        h.Layer.Faulted += (_, _) =>
        {
            sent = h.Link.SentSoFar();
            throw new IOException(Broken);
        };

        TrackUntilStopped(h, polled).ShouldBeTrue("what the listener threw was lost");

        sent.Where(c => c.StartsWith("stop|", StringComparison.Ordinal)).TakeLast(2)
            .ShouldBe(["stop|1|False", "stop|2|False"]);
        IsParkedAtSafe(h);
        parking.ShouldBe([Safe.Name]);
        h.Faults.ShouldBe([Passed]);
    }

    // One look finds both: that axis 2 has not obeyed an earlier stop, and that the limit is passed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Neither_does_a_notice_that_fails_ahead_of_the_one_of_the_limit(bool polled)
    {
        using var h = ParkingAtSafe();
        Stand(h, Up(h, 12.5 / 15));
        var turning = true;
        h.Link.AlterReply = (command, reply) =>
            Volatile.Read(ref turning) && command.StartsWith("axisstatus|2", StringComparison.Ordinal)
                ? "=False|False|True"
                : reply;
        h.Layer.ReportFault("Something else failed");
        h.Layer.Tracking = true;
        h.Faults.Clear();
        h.Layer.Faulted += (_, message) =>
        {
            // At rest at last, before the park has to wait for it.
            if (message == Passed) Volatile.Write(ref turning, false);
            throw new IOException(Broken);
        };

        // Later than the setting of the counters, or a polled position would be passed over.
        h.Clock.Advance(0.5);
        LookThrows(h, polled).ShouldBeFalse("one reading past a limit stops nothing");
        // As long as an axis is given to stop.
        h.Clock.Advance(10);
        LookThrows(h, polled).ShouldBeTrue("what the listener threw was lost");

        h.Faults.ShouldBe([DidNotStop, Passed]);
        IsParkedAtSafe(h);
    }

    [Fact]
    public void A_listener_that_fails_as_the_park_begins_does_not_end_it()
    {
        using var h = ParkingAtSafe();
        var dropped = DroppedBy(h);
        var told = 0;
        h.Layer.ParkingAtLimit += (_, _) =>
        {
            Interlocked.Increment(ref told);
            throw new IOException(Broken);
        };

        TrackUntilStopped(h, polled: true);

        IsParkedAtSafe(h);
        Volatile.Read(ref told).ShouldBe(1);
        h.Faults.ShouldBe([Passed]);
        h.Layer.Fault.ShouldBeNull();
        var line = dropped.ShouldHaveSingleItem();
        (line.Level, line.Message).ShouldBe((NoteLevel.Warning, DroppedLine("a park at a limit")));
    }

    // The log of a mount is sent to others: what names this computer or a folder of it stays out.
    [Theory]
    [InlineData(@"Access to 'C:\Users\someone\settings.json' is denied")]
    [InlineData("Access to /home/someone/settings.json is denied")]
    [InlineData("computer")]
    [InlineData("user")]
    public void The_line_leaves_out_a_message_that_names_a_place_or_a_person(string message)
    {
        using var h = German();
        var dropped = DroppedBy(h);
        var thrown = message switch
        {
            "computer" => $"No answer from {Environment.MachineName.ToLowerInvariant()}",
            "user" => $"Not allowed for {Environment.UserName}",
            _ => message
        };
        h.Layer.ParkingAtNamed += (_, _) => throw new IOException(thrown);

        _ = h.Layer.ParkAt(Safe.Position, Safe.Name);

        dropped.ShouldHaveSingleItem().Message.ShouldBe(
            "A listener told of a park at a named position failed; the mount went on without it: IOException");
    }

    [Fact]
    public async Task A_park_by_name_is_made_and_its_caller_gets_no_error()
    {
        using var h = German();
        var dropped = DroppedBy(h);
        h.Layer.ParkingAtNamed += (_, _) => throw new IOException(Broken);

        await h.Layer.ParkAt(Safe.Position, Safe.Name).WaitAsync(Limit);

        (h.Layer.AtPark, h.Layer.Slewing).ShouldBe((true, false));
        h.Position().Axis1Degrees.ShouldBe(Safe.Position.Axis1Degrees, 0.01);
        h.Faults.ShouldBeEmpty();
        dropped.ShouldHaveSingleItem().Message.ShouldBe(DroppedLine("a park at a named position"));
    }

    // It is what a motion that was cancelled ends with. Nobody cancelled this one, so nobody else sees to its end.
    [Fact]
    public void A_park_is_over_though_its_listener_throws_as_if_cancelled()
    {
        using var h = German();
        h.Layer.ParkedChanged += (_, _) => throw new OperationCanceledException(Broken);

        var park = h.Layer.Park();
        SpinWait.SpinUntil(() => park.IsCompleted, Limit).ShouldBeTrue("the park did not end");

        (h.Layer.AtPark, h.Layer.Slewing).ShouldBe((true, false));
        h.Faults.ShouldBe([Broken]);
    }

    // The other side of the two about a listener: this one was cancelled, and whoever did that sees to the rest.
    [Fact]
    public async Task A_GoTo_that_was_cancelled_is_told_of_as_cancelled_and_not_as_failed()
    {
        using var h = German();
        h.Layer.Tracking = true;
        var lines = new ConcurrentQueue<string>();
        h.Layer.Noted += (_, note) =>
        {
            if (note.Method == "GoToAsync") lines.Enqueue(note.Message);
        };
        using var held = new ManualResetEventSlim();
        h.OnPause = _ =>
        {
            if (held.IsSet) return;
            h.Run.Reset();
            held.Set();
        };
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(1, 20));
        held.Wait(Limit).ShouldBeTrue("the slew never waited");

        await h.Interrupt(slew, h.Layer.AbortSlew);

        slew.IsCanceled.ShouldBeTrue();
        lines.ShouldBe(["GoTo cancelled by command"]);
        h.Layer.LastError.ShouldBeNull();
        h.Faults.ShouldBeEmpty();
        (h.Layer.Slewing, h.Layer.Tracking).ShouldBe((false, true));
    }

    [Fact]
    public void An_auto_home_is_over_though_its_listener_throws_as_if_cancelled()
    {
        using var h = new LayerHarness();
        h.Layer.AutoHomeCompleted += (_, _) => throw new OperationCanceledException(Broken);

        var search = h.Layer.AutoHome();
        SpinWait.SpinUntil(() => search.IsCompleted, Limit).ShouldBeTrue("the auto home did not end");

        h.Layer.Slewing.ShouldBeFalse();
        h.Faults.ShouldBe([Broken]);
    }

    // Told of on a thread that nobody waits for, where anything thrown would end the server. If the guard this holds is
    // ever lost, the test host itself ends: that is the fault it guards against.
    [Fact]
    public void A_park_that_fails_is_the_fault_though_its_notice_fails_too()
    {
        using var h = ParkingAtSafe();
        var dropped = DroppedBy(h);
        h.Layer.Faulted += (_, _) => throw new IOException(Broken);
        Stand(h, Up(h, 12.5 / 15));
        h.Pulses.CancelFails = true;

        for (var look = 0; look < 6 && h.Faults.Count == 0; look++)
        {
            h.Clock.Advance(0.5);
            LookThrows(h, polled: true);
        }

        h.Layer.LimitParksAsked.ShouldBe(1);
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == 1, Limit).ShouldBeTrue("the park was not settled");
        const string failed = "Parking at the limit failed: A guide pulse did not end";
        h.Faults.ShouldBe([Passed, failed]);
        h.Layer.Fault.ShouldBe(failed);
        (h.Layer.AtPark, h.Layer.Slewing, h.Layer.Tracking).ShouldBe((false, false, false));
        dropped.ShouldHaveSingleItem().Message.ShouldBe(DroppedLine("a park that failed"));
    }

    // With only the first axis's counter set, the limits would be watched from a place the mount is not at.
    [Fact]
    public void A_ReSync_sets_both_axes_and_the_limit_is_seen_from_there()
    {
        using var h = German();
        h.Layer.Tracking = true;
        var dropped = DroppedBy(h);
        var written = new List<Axis>();
        h.Layer.CounterWritten += (_, write) =>
        {
            written.Add(write.Axis);
            throw new IOException(Broken);
        };
        var place = Up(h, 12.5 / 15);

        Attempt(() => h.Layer.ReSyncToPark(place));

        written.ShouldBe([Axis.Axis1, Axis.Axis2]);
        h.Position().Axis1Degrees.ShouldBe(place.Axis1Degrees, 0.01);
        h.Position().Axis2Degrees.ShouldBe(place.Axis2Degrees, 0.01);
        var line = DroppedLine("a position counter written");
        dropped.Select(note => note.Message).ShouldBe([line, line]);
        var sent = h.Link.SentSoFar().Length;
        for (var poll = 0; poll < 6; poll++) Poll(h);
        IsStopped(h, sent);
    }

    [Fact]
    public void A_sync_sets_both_axes_and_the_mount_goes_on_tracking()
    {
        using var h = German();
        Stand(h, Up(h, 3.0 / 15));
        var target = At(h, 4.0 / 15, 21);
        var written = new List<Axis>();
        h.Layer.CounterWritten += (_, write) =>
        {
            written.Add(write.Axis);
            throw new IOException(Broken);
        };

        Attempt(() => h.Layer.SyncToCoordinates(target));

        written.ShouldBe([Axis.Axis1, Axis.Axis2]);
        h.ErrorArcseconds(target).ShouldBeLessThan(20);
        h.Layer.Tracking.ShouldBeTrue();
        h.Faults.ShouldBeEmpty();
    }
}
