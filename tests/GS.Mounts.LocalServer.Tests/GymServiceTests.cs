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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The run of Gym, with a mount that is where the clock says. The clock goes on only when the run has looked at the
/// mount, or is a beat late; where the mount is never depends on how fast either is.
/// </summary>
public sealed class GymServiceTests : IDisposable
{
    private static readonly AxisPosition Home = new(90, 90);
    private static readonly Guid Page = Guid.NewGuid();
    private static readonly GymTicks Ticks = new(true, true, true, true, true);

    private static readonly PointingOptions Options = new()
    {
        Geometry = new GeometryOptions(AlignmentMode.GermanPolar, 40)
        {
            HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15
        },
        Site = new ObservingSite(40, 0, 0), HomePosition = Home, ParkPosition = Home, MinimumAltitudeDegrees = 0
    };

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2027, 1, 1, 20, 0, 0, TimeSpan.Zero));
    private readonly RecordingMonitor _monitor = new();
    private readonly GymFiles _files = new(null, 1);
    private readonly FakeGymMount _mount;
    private GymService _gym;
    private SlotSettings _slot = new() { Slot = 1, Gym = new GymSettings { Range = new GymRange(5, 5, 5, 5) } };
    private bool _pageThere = true;
    private bool _pageSeen = true;

    public GymServiceTests()
    {
        _mount = new FakeGymMount(_time) { Options = Options };
        _gym = new GymService(1, () => _slot, _mount, _files,
            range => _slot = _slot with { Gym = _slot.Gym with { Range = range } }, _monitor, _time);
    }

    public void Dispose()
    {
        _mount.Let.Set();
        _mount.LetStop.Set();
        _gym.Dispose();
    }

    // ---- Driving it --------------------------------------------------------------------------------------

    /// <summary>A mount that turns as the clock does, and writes down what it is told.</summary>
    private sealed class FakeGymMount(TimeProvider time) : IGymMount
    {
        private readonly Lock _gate = new();
        private AxisPosition _from = Home, _to = Home;
        private DateTimeOffset _begun, _ends;
        private long _stops, _looks;

        public PointingOptions? Options { get; set; }
        public GymMountInfo Base { get; set; } = new(new object(), Home, false, false, false, false, null, true, 0, false,
            false, null);
        public bool Lost { get; set; }
        public Dictionary<string, string> Settings { get; } = new() { ["Limits"] = "a", ["Pec"] = "a", ["DisplayName"] = "a" };
        public ConcurrentQueue<string> Told { get; } = new();
        /// <summary>Called inside MoveTo, before it is known to the mount.</summary>
        public Action? OnMove { get; set; }
        public ManualResetEventSlim Let { get; } = new(true);
        public ManualResetEventSlim InMove { get; } = new();
        public bool Held { get; private set; }
        /// <summary>A move ends at once, as one that failed.</summary>
        public bool Fails { get; set; }
        public long Looks => Interlocked.Read(ref _looks);
        public int Moves => Told.Count(t => t.StartsWith("move", StringComparison.Ordinal));

        private AxisPosition At
        {
            get
            {
                var now = time.GetUtcNow();
                if (now >= _ends) return _to;
                var part = (now - _begun) / (_ends - _begun);
                return new(_from.Axis1Degrees + (_to.Axis1Degrees - _from.Axis1Degrees) * part,
                    _from.Axis2Degrees + (_to.Axis2Degrees - _from.Axis2Degrees) * part);
            }
        }

        public AxisPosition Stand
        {
            get
            {
                lock (_gate) return At;
            }
            set
            {
                lock (_gate) (_from, _to, _ends) = (value, value, default);
            }
        }

        public GymMountInfo? Info()
        {
            Interlocked.Increment(ref _looks);
            lock (_gate)
                return Lost ? null : Base with { At = At, Moving = time.GetUtcNow() < _ends, Stops = _stops };
        }

        public PointingOptions? InForce() => Options;

        public GymPrint Print()
        {
            lock (Settings) return new(new Dictionary<string, string>(Settings));
        }

        public void Save(string name, string value)
        {
            lock (Settings) Settings[name] = value;
        }

        public IDisposable Hold()
        {
            Held = true;
            return new Release(() => Held = false);
        }

        private sealed class Release(Action done) : IDisposable
        {
            public void Dispose() => done();
        }

        public Task MoveTo(AxisPosition target)
        {
            OnMove?.Invoke();
            InMove.Set();
            Let.Wait();
            Told.Enqueue($"move {target.Axis1Degrees:0.###} {target.Axis2Degrees:0.###}");
            lock (_gate)
            {
                _from = At;
                var degrees = Math.Max(Math.Abs(target.Axis1Degrees - _from.Axis1Degrees),
                    Math.Abs(target.Axis2Degrees - _from.Axis2Degrees));
                var takes = TimeSpan.FromSeconds(0.3 + degrees / 2);
                (_to, _begun, _ends) = (target, time.GetUtcNow(), time.GetUtcNow() + takes);
                return Fails ? Task.FromException(new InvalidOperationException("It was given up")) : Task.Delay(takes, time);
            }
        }

        private void Stop(string how)
        {
            lock (_gate)
            {
                _stops++;
                (_from, _to, _ends) = (At, At, default);
            }
            Told.Enqueue(how);
        }

        /// <summary>A stop from somewhere else.</summary>
        public void StopElsewhere() => Stop("other stop");
        public void StopNow()
        {
            LetStop.Wait();
            Stop("stop");
        }

        public ManualResetEventSlim LetStop { get; } = new(true);
        public void StopGently() => Stop("brake");
        /// <summary>What the encoders read for where the mount stands; null without them.</summary>
        public Func<AxisPosition, AxisPosition>? Encoders { get; set; }
        public (AxisPosition Encoders, AxisPosition Counts)? ReadEncoders()
        {
            if (Encoders is not { } read) return null;
            lock (_gate)
            {
                // Asked only of a mount that stands still.
                (time.GetUtcNow() >= _ends).ShouldBeTrue();
                return (read(At), At);
            }
        }
        public void SetTracking(bool on) => Told.Enqueue(on ? "tracking on" : "tracking off");
    }

    // Lets the clock go on, a tenth of a second each time the run has looked, until something is so.
    private void Until(Func<bool> condition, string what)
    {
        var given = Stopwatch.StartNew();
        while (!condition())
        {
            if (given.Elapsed > TimeSpan.FromSeconds(120)) throw new TimeoutException($"Waited for {what}");
            var looks = _mount.Looks;
            if (_pageThere) _gym.Here(Page, _pageSeen);
            _time.Advance(TimeSpan.FromMilliseconds(100));
            // Without a sleep, which would be far longer than the run takes. If the run is not waiting for the clock
            // just now, it goes on all the same.
            var beat = Stopwatch.StartNew();
            var spin = new SpinWait();
            while (_mount.Looks == looks && !_gym.Finished.IsCompleted && beat.ElapsedMilliseconds < 5)
                spin.SpinOnce(sleep1Threshold: -1);
        }
    }

    private void Ends(GymEnd how)
    {
        Until(() => _gym.Finished.IsCompleted, $"the run to end: {how}");
        var state = _gym.Read();
        state.End.ShouldBe(how, state.Why?.ToString());
        state.Phase.ShouldBe(GymPhase.Idle);
        _gym.Running.ShouldBeFalse();
        _mount.Held.ShouldBeFalse();
    }

    private void Asked(GymQuestion question) => Until(() => _gym.Read().Question == question, $"the question {question}");

    private static GymRequest Want(params GymTest[] tests) =>
        new(Page, [.. tests.Select(t => new GymChoice(t))], 1, Ticks, Agreed: true);

    private void Started(GymRequest request) => _gym.Start(request).Select(r => r.Key).ShouldBeEmpty();

    // As after a cable check of an earlier session, and the user's word that nothing has changed.
    private void Checked(int degrees = 5)
    {
        var area = new GymArea();
        for (var axis1 = -degrees; axis1 <= degrees; axis1++) area.Swept(axis1, -degrees, degrees);
        _files.Save(new GymCableRecord(_time.GetUtcNow().UtcDateTime, Home, AlignmentMode.GermanPolar, false, Home, area.Lines()));
        _gym.CablesUnchanged();
    }

    private void Range(int degrees) =>
        _slot = _slot with { Gym = _slot.Gym with { Range = new GymRange(degrees, degrees, degrees, degrees) } };

    private GymArea Cleared() =>
        _files.Cable().ShouldNotBeNull().AreaFor(Home, AlignmentMode.GermanPolar, false, Home).ShouldNotBeNull();

    private void Moved(int atLeast = 1) => Until(() => _mount.Moves >= atLeast, $"{atLeast} moves");

    // ---- A run that goes well ----------------------------------------------------------------------------

    [Fact]
    public void A_run_does_its_tests_and_comes_back()
    {
        Checked();

        Started(Want(GymTest.Axis1Sweep, GymTest.Axis2Sweep) with { Loops = 2 });
        _mount.Held.ShouldBeTrue();
        _gym.Running.ShouldBeTrue();
        Ends(GymEnd.Finished);

        _mount.Stand.ShouldBe(Home);
        _mount.Told.ShouldNotContain("stop");
        var results = _gym.Read().Results;
        results.Select(r => (r.Choice.Test, r.Loop, r.Outcome)).ShouldBe(
        [
            (GymTest.Axis1Sweep, 1, GymOutcome.Completed), (GymTest.Axis2Sweep, 1, GymOutcome.Completed),
            (GymTest.Axis1Sweep, 2, GymOutcome.Completed), (GymTest.Axis2Sweep, 2, GymOutcome.Completed)
        ]);
        results[0].Figures["Axis1Used"].ShouldBe(10);
        // And it is all kept.
        _files.Map().Times(Axis.Axis1, 92).ShouldBe(4);
        var run = _files.Runs().ShouldHaveSingleItem();
        run.End.ShouldBe(GymEnd.Finished);
        run.Tests.Count.ShouldBe(4);
    }

    [Fact]
    public void There_is_a_rest_between_loops()
    {
        Checked();
        _slot = _slot with { Gym = _slot.Gym with { RestSeconds = 30 } };
        Started(Want(GymTest.HomeMark) with { Loops = 2 });
        Asked(GymQuestion.HomeMark);
        _gym.Answer(true);
        Until(() => _gym.Read().Phase == GymPhase.Resting, "the rest");
        var began = _time.GetUtcNow();

        Asked(GymQuestion.HomeMark);

        (_time.GetUtcNow() - began).ShouldBeGreaterThan(TimeSpan.FromSeconds(28));
        _gym.Answer(true);
        Ends(GymEnd.Finished);
    }

    [Fact]
    public void Tracking_is_as_it_was_after_a_finished_run_and_off_after_a_stop()
    {
        Checked();
        _mount.Base = _mount.Base with { Tracking = true };

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
        _mount.Told.First().ShouldBe("tracking off");
        _mount.Told.Last().ShouldBe("tracking on");

        _mount.Told.Clear();
        Started(Want(GymTest.Axis1Sweep));
        Moved();
        _gym.Stop();
        Ends(GymEnd.Stopped);
        _mount.Told.ShouldNotContain("tracking on");

        _mount.Told.Clear();
        _mount.Stand = Home;
        _mount.Base = _mount.Base with { Tracking = false };
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
        _mount.Told.ShouldNotContain("tracking on");
    }

    // ---- Starting ----------------------------------------------------------------------------------------

    [Fact]
    public void A_start_that_is_refused_says_why_and_tells_the_mount_nothing()
    {
        Checked();

        _gym.Start(Want(GymTest.Axis1Sweep) with { Agreed = false }).ShouldHaveSingleItem().Key.ShouldBe("GymNotAgreed");

        _gym.Running.ShouldBeFalse();
        _mount.Told.ShouldBeEmpty();
        _mount.Held.ShouldBeFalse();
    }

    [Fact]
    public void A_second_start_is_refused_while_a_run_is_on()
    {
        Checked();
        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);

        _gym.Start(Want(GymTest.Axis1Sweep)).ShouldHaveSingleItem().Key.ShouldBe("GymRunning");

        _gym.Answer(true);
        Ends(GymEnd.Finished);
    }

    [Fact]
    public void After_a_connection_only_the_cable_check_runs_until_the_question_is_answered()
    {
        Checked();
        _mount.Base = _mount.Base with { Connection = new object() };
        _gym.Read().CablesAnswered.ShouldBeFalse();
        _gym.Start(Want(GymTest.Axis1Sweep)).ShouldHaveSingleItem().Key.ShouldBe("GymCablesNotAnswered");

        Started(Want(GymTest.CableCheck));
        Ends(GymEnd.Finished);

        // The check is an answer too.
        _gym.Read().CablesAnswered.ShouldBeTrue();
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);

        _mount.Base = _mount.Base with { Connection = new object() };
        _gym.CablesUnchanged();
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_cable_check_made_because_something_changed_goes_everywhere_again(bool sameConnection)
    {
        Checked();
        // Nothing is left to look at: that is how a check ends that nobody had a reason for.
        Started(Want(GymTest.CableCheck));
        Ends(GymEnd.Finished);
        _mount.Moves.ShouldBe(0);

        if (!sameConnection) _mount.Base = _mount.Base with { Connection = new object() };
        var check = Want(GymTest.CableCheck) with { Afresh = sameConnection };
        _gym.Preview(check).ShouldHaveSingleItem().Moves.ShouldNotBeEmpty();
        Started(check);
        Moved();
        _gym.Read().CablesAnswered.ShouldBeFalse("nobody knows yet whether the cables are clear");
        Ends(GymEnd.Finished);

        _gym.Read().CablesAnswered.ShouldBeTrue();
        Cleared().IsClear(new(5, 5)).ShouldBeTrue();
    }

    [Fact]
    public void A_check_made_afresh_that_is_stopped_leaves_only_what_it_cleared()
    {
        Checked();
        Started(Want(GymTest.CableCheck) with { Afresh = true });
        Moved();
        _gym.Stop();
        Ends(GymEnd.Stopped);

        Cleared().IsClear(new(-5, -5)).ShouldBeFalse();
        _gym.Start(Want(GymTest.Axis1Sweep)).ShouldHaveSingleItem().Key.ShouldBe("GymCablesNotAnswered");
    }

    [Fact]
    public void A_workout_smaller_than_the_range_keeps_within_it_and_the_range_stays_as_it_is()
    {
        Checked();
        var small = Want(GymTest.CableCheck, GymTest.Axis1Sweep) with { Within = new GymRange(2, 30, 30, 30) };
        var plan = _gym.Preview(small)[1];
        plan.Moves.Min(m => m.To.Axis1Degrees).ShouldBe(Home.Axis1Degrees - 2);
        plan.Moves.Max(m => m.To.Axis1Degrees).ShouldBe(Home.Axis1Degrees + 5, "the range still holds");

        Started(small);
        Ends(GymEnd.Finished);

        _gym.Read().Range.ShouldBe(new GymRange(5, 5, 5, 5));
    }

    [Fact]
    public void What_a_start_would_be_refused_for_can_be_asked_without_starting()
    {
        Checked();
        _gym.WhyNot(Want(GymTest.Axis1Sweep) with { Agreed = false }).ShouldBeEmpty();
        _gym.WhyNot(Want(GymTest.Axis1Sweep) with { Ticks = Ticks with { CablesFree = false } })
            .ShouldHaveSingleItem().Key.ShouldBe("GymTicksMissing");
        (_gym.Running, _mount.Told.Count, _mount.Held).ShouldBe((false, 0, false));

        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);
        _gym.WhyNot(Want(GymTest.Axis1Sweep)).ShouldHaveSingleItem().Key.ShouldBe("GymRunning");
    }

    [Fact]
    public void The_page_is_told_the_range_its_ways_and_the_warnings()
    {
        _mount.Options = Options with { MinimumAltitudeDegrees = null };

        var state = _gym.Read();

        state.Range.ShouldBe(new GymRange(5, 5, 5, 5));
        state.Sides.ShouldBe([GymSide.East, GymSide.West, GymSides.Of(Options.Geometry, Axis.Axis2, false),
            GymSides.Of(Options.Geometry, Axis.Axis2, true)]);
        state.Warnings.ShouldHaveSingleItem().Key.ShouldBe("GymWarnNoHorizon");
    }

    [Fact]
    public void The_agreement_is_logged_and_asked_for_at_every_start()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);

        _monitor.Entries.ShouldContain(e => e.Message.Contains("agreed to the risks|2027-01-01"));
        _gym.Start(Want(GymTest.Axis1Sweep) with { Agreed = false }).ShouldHaveSingleItem().Key.ShouldBe("GymNotAgreed");
    }

    [Fact]
    public void Showing_it_first_sends_nothing()
    {
        Checked(0);

        var plans = _gym.Preview(Want(GymTest.CableCheck, GymTest.Axis1Sweep));

        plans.Count.ShouldBe(2);
        // The second is planned in what the first clears.
        plans.ShouldAllBe(p => p.CannotRun == null && p.Moves.Count > 0);
        _mount.Told.ShouldBeEmpty();
        _files.Map().Times(Axis.Axis1, 92).ShouldBe(0);
        Cleared().IsClear(new(5, 5)).ShouldBeFalse();
    }

    // ---- Stops -------------------------------------------------------------------------------------------

    [Fact]
    public void Nothing_is_sent_after_a_stop()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep, GymTest.Axis2Sweep) with { Loops = 3 });
        Moved(2);

        _gym.Stop();
        Ends(GymEnd.Stopped);

        _mount.Told.SkipWhile(t => t != "stop").ShouldAllBe(t => t == "stop");
        _gym.Read().Results.ShouldHaveSingleItem().Outcome.ShouldBe(GymOutcome.Stopped);
    }

    [Fact]
    public async Task A_stop_between_the_look_and_the_command_stops_the_mount_again()
    {
        Checked();
        _mount.OnMove = () => _mount.StopElsewhere();

        Started(Want(GymTest.Axis1Sweep));
        // At once: the clock stands still.
        await _gym.Finished.WaitAsync(TimeSpan.FromSeconds(30));
        Ends(GymEnd.Stopped);

        _mount.Moves.ShouldBe(1);
        _mount.Told.Last().ShouldBe("stop");
    }

    [Fact]
    public void Stop_does_not_wait_for_a_command_that_hangs()
    {
        Checked();
        _mount.Let.Reset();
        Started(Want(GymTest.Axis1Sweep));
        _mount.InMove.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();

        _gym.Stop();

        _mount.Told.ShouldBe(["stop"]);
        _gym.Finished.IsCompleted.ShouldBeFalse();
        // The command gets through after all, and is stopped as well.
        _mount.Let.Set();
        Ends(GymEnd.Stopped);
        _mount.Moves.ShouldBe(1);
        _mount.Told.Last().ShouldBe("stop");
    }

    [Fact]
    public void A_stop_from_elsewhere_ends_the_run()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _mount.StopElsewhere();

        Ends(GymEnd.Stopped);
        _mount.Told.SkipWhile(t => t != "other stop").ShouldNotContain(t => t.StartsWith("move"));
    }

    [Fact]
    public void Stop_stops_the_mount_without_a_run() // the button is always there
    {
        _gym.Stop();

        _mount.Told.ShouldBe(["stop"]);
    }

    [Theory]
    [InlineData(GymEnd.Slept)]
    [InlineData(GymEnd.Closing)]
    [InlineData(GymEnd.TabOff)]
    public void The_session_ends_a_run_and_says_why(GymEnd why)
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _gym.End(why);

        Ends(why);
        _mount.Told.ShouldContain("stop");
    }

    [Fact]
    public void Closing_it_ends_the_run_and_refuses_another()
    {
        Checked();
        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);

        _gym.Dispose();

        Ends(GymEnd.Closing);
        _gym.Start(Want(GymTest.HomeMark)).ShouldNotBeEmpty();
    }

    [Fact]
    public void A_mount_lost_during_a_question_is_never_moved_by_the_old_run()
    {
        Checked();
        Started(Want(GymTest.HomeMark, GymTest.Axis1Sweep));
        Asked(GymQuestion.HomeMark);
        var moves = _mount.Moves;

        _mount.Base = _mount.Base with { Connection = new object() };
        _gym.Answer(true);

        Ends(GymEnd.LinkLost);
        _mount.Moves.ShouldBe(moves);
        // That connection is somebody else's.
        _mount.Told.ShouldNotContain("stop");
    }

    [Fact]
    public void A_mount_that_is_gone_ends_the_run()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _mount.Lost = true;

        Ends(GymEnd.LinkLost);
    }

    [Fact]
    public void Another_program_that_connects_ends_it_gently()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _mount.Base = _mount.Base with { OtherClient = true };

        Ends(GymEnd.OtherClient);
        _mount.Told.Last().ShouldBe("brake");
        _mount.Told.ShouldNotContain("stop");
    }

    // ---- The page ----------------------------------------------------------------------------------------

    [Fact]
    public void A_silent_page_ends_the_run()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 100 });
        Moved();

        _pageThere = false;

        Ends(GymEnd.PageLost);
        _mount.Told.Last().ShouldBe("stop");
    }

    [Fact]
    public void Another_page_does_not_speak_for_the_one_that_started_it()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 100 });
        Moved();
        var other = Guid.NewGuid();
        _gym.Left(other);
        _gym.Here(other, visible: false);
        Moved(_mount.Moves + 2);

        _pageThere = false;
        Until(() =>
        {
            _gym.Here(other, visible: true);
            return _gym.Finished.IsCompleted;
        }, "the end");

        _gym.Read().End.ShouldBe(GymEnd.PageLost);
    }

    [Fact]
    public void A_hidden_page_only_pauses_it()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _pageSeen = false;
        Until(() => _gym.Read().Phase == GymPhase.Paused, "the pause");
        var moves = _mount.Moves;
        // Silent as well, as a page that nobody sees may be, for far longer than a page that is seen may.
        _pageThere = false;
        var began = _time.GetUtcNow();
        Until(() => _time.GetUtcNow() - began > TimeSpan.FromMinutes(2), "two minutes");
        _mount.Moves.ShouldBe(moves);
        _gym.Running.ShouldBeTrue();

        (_pageThere, _pageSeen) = (true, true);
        Ends(GymEnd.Finished);
        _mount.Moves.ShouldBeGreaterThan(moves);
    }

    [Fact]
    public void Leaving_the_tab_brakes_gently()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _gym.Left(Page);
        var moves = _mount.Moves;

        Ends(GymEnd.PageLeft);
        // At most the one that was on its way already, of the many that the sweep has.
        _mount.Moves.ShouldBeLessThanOrEqualTo(moves + 1);
        _mount.Told.Last().ShouldBe("brake");
        _mount.Told.ShouldNotContain("stop");
    }

    // ---- Questions ---------------------------------------------------------------------------------------

    [Fact]
    public void Still_watching_is_asked_and_the_run_goes_on_with_a_yes()
    {
        Checked();
        _slot = _slot with { Gym = _slot.Gym with { WatchMinutes = 5 } };
        Started(Want(GymTest.Axis1Sweep) with { Loops = 1000 });
        var began = _time.GetUtcNow();

        Asked(GymQuestion.StillWatching);
        (_time.GetUtcNow() - began).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMinutes(5));
        var moves = _mount.Moves;
        _gym.Answer(true);

        Moved(moves + 1);
        _gym.Stop();
        Ends(GymEnd.Stopped);
    }

    [Fact]
    public void No_answer_to_still_watching_ends_the_run()
    {
        Checked();
        _slot = _slot with { Gym = _slot.Gym with { WatchMinutes = 5 } };
        Started(Want(GymTest.Axis1Sweep) with { Loops = 1000 });
        Asked(GymQuestion.StillWatching);
        var (moves, began) = (_mount.Moves, _time.GetUtcNow());

        Ends(GymEnd.NotWatching);

        (_time.GetUtcNow() - began).ShouldBeGreaterThan(TimeSpan.FromSeconds(58));
        _mount.Moves.ShouldBe(moves);
        _mount.Told.Last().ShouldBe("brake");
    }

    [Fact]
    public void A_cable_question_nobody_answers_ends_it_too()
    {
        Range(46);
        _slot = _slot with { Gym = _slot.Gym with { WatchMinutes = 5 } };
        Checked(44);
        Started(Want(GymTest.CableCheck));
        Asked(GymQuestion.StillClear);
        var (moves, began) = (_mount.Moves, _time.GetUtcNow());

        Ends(GymEnd.NotWatching);

        (_time.GetUtcNow() - began).ShouldBeGreaterThan(TimeSpan.FromMinutes(4.9));
        _mount.Moves.ShouldBe(moves);
    }

    [Fact]
    public void A_question_answered_no_goes_back_the_way_it_came_and_keeps_what_was_cleared()
    {
        Range(46);
        Checked(44);
        Started(Want(GymTest.CableCheck, GymTest.Axis1Sweep));
        Asked(GymQuestion.StillClear);
        var there = _mount.Stand;
        GymServiceTests.Far(there, Home).ShouldBe(45, 0.01);
        var told = _mount.Told.Count;

        _gym.Answer(false);
        Ends(GymEnd.NotClear);

        _mount.Stand.ShouldBe(Home);
        // Over the very places it had just passed, with the other axis still.
        _mount.Told.Skip(told).Where(t => t.StartsWith("move")).ShouldAllBe(t => t.StartsWith("move 90 "));
        var cleared = Cleared();
        cleared.IsClear(new(44, 44)).ShouldBeTrue();
        for (var degree = -46; degree <= 46; degree++)
        {
            cleared.IsClear(new(45, degree)).ShouldBeFalse($"45, {degree}");
            cleared.IsClear(new(degree, 45)).ShouldBeFalse($"{degree}, 45");
        }
        _gym.Read().Results.ShouldHaveSingleItem().Outcome.ShouldBe(GymOutcome.Stopped);
    }

    private static double Far(AxisPosition a, AxisPosition b) =>
        Math.Max(Math.Abs(a.Axis1Degrees - b.Axis1Degrees), Math.Abs(a.Axis2Degrees - b.Axis2Degrees));

    [Fact]
    public void A_home_mark_that_is_off_is_a_warning_and_the_user_decides()
    {
        Checked();
        Started(Want(GymTest.HomeMark, GymTest.Axis1Sweep));
        Asked(GymQuestion.HomeMark);
        _gym.Answer(false);
        Asked(GymQuestion.GoOn);
        _gym.Read().Why.ShouldNotBeNull().Key.ShouldBe("GymMarkOff");
        _gym.Answer(true);
        Ends(GymEnd.Finished);
        _gym.Read().Results.Select(r => r.Outcome).ShouldBe([GymOutcome.Warn, GymOutcome.Completed]);

        Started(Want(GymTest.HomeMark, GymTest.Axis1Sweep));
        Asked(GymQuestion.HomeMark);
        _gym.Answer(false);
        Asked(GymQuestion.GoOn);
        _gym.Answer(false);
        Ends(GymEnd.Stopped);
    }

    // ---- Settings ----------------------------------------------------------------------------------------

    [Fact]
    public void A_safety_setting_changed_in_the_middle_of_a_move_stops_it()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep) with { Tests = [new GymChoice(GymTest.Axis1Sweep, GymWay.Fast)] });
        Until(() => Far(_mount.Stand, Home) > 1, "the middle of a move");
        var moves = _mount.Moves;

        _mount.Save("Limits", "b");
        _gym.SettingsSaved();

        Ends(GymEnd.SettingChanged);
        _gym.Read().Why.ShouldNotBeNull().Figures.ShouldBe(["Limits"]);
        _mount.Moves.ShouldBe(moves);
        _mount.Told.ShouldContain("stop");
        // It did not get to the end of the move.
        Far(_mount.Stand, Home).ShouldBeInRange(1, 4.9);
    }

    // Whoever saves may hold what the stop waits for.
    [Fact]
    public async Task Saving_a_setting_does_not_wait_for_the_stop()
    {
        Checked();
        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);
        _mount.Save("Limits", "b");
        _mount.LetStop.Reset();

        await Task.Run(_gym.SettingsSaved).WaitAsync(TimeSpan.FromSeconds(30));

        _mount.Told.ShouldNotContain("stop");
        _mount.LetStop.Set();
        Ends(GymEnd.SettingChanged);
    }

    // Nothing told the run of it: it looks for itself before each move.
    [Fact]
    public void A_safety_setting_changed_unheard_ends_it_before_the_next_move()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();
        var moves = _mount.Moves;

        _mount.Save("Limits", "b");

        Ends(GymEnd.SettingChanged);
        _mount.Moves.ShouldBeLessThanOrEqualTo(moves + 1);
    }

    [Fact]
    public void Settings_that_do_not_come_into_force_end_it()
    {
        Checked();
        Started(Want(GymTest.HomeMark, GymTest.Axis1Sweep));
        Asked(GymQuestion.HomeMark);
        var moves = _mount.Moves;
        _mount.Options = null;
        _gym.Answer(true);

        Ends(GymEnd.SettingChanged);

        _mount.Moves.ShouldBe(moves);
    }

    [Fact]
    public void A_results_setting_changed_pauses_and_the_test_is_done_again()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _mount.Save("Pec", "b");
        _gym.SettingsSaved();
        Asked(GymQuestion.GoOn);
        var state = _gym.Read();
        state.Phase.ShouldBe(GymPhase.Paused);
        state.Why.ShouldNotBeNull().Key.ShouldBe("GymSettingUsedChanged");
        _mount.Told.ShouldNotContain("stop");
        _gym.Answer(true);
        Ends(GymEnd.Finished);

        _gym.Read().Results.Select(r => r.Outcome).ShouldBe([GymOutcome.Stopped, GymOutcome.Completed]);
        _files.Runs()[^1].Print.Values["Pec"].ShouldBe("b");
    }

    [Fact]
    public void A_setting_that_matters_to_neither_changes_nothing()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved();

        _mount.Save("DisplayName", "b");
        _gym.SettingsSaved();

        Ends(GymEnd.Finished);
        _gym.Read().Results.ShouldHaveSingleItem().Outcome.ShouldBe(GymOutcome.Completed);
    }

    // ---- Moves that are not made -------------------------------------------------------------------------

    [Fact]
    public void A_move_that_fails_its_check_is_skipped_and_the_next_test_runs()
    {
        Range(30);
        Checked(30);
        Started(Want(GymTest.Axis2Sweep, GymTest.HomeMark));
        Moved();

        // In force with no word of it: the first half of the sweep now ends past the limit.
        _mount.Options = Options with { MinimumAltitudeDegrees = 36 };
        Asked(GymQuestion.HomeMark);
        _gym.Answer(true);
        Ends(GymEnd.Finished);

        var results = _gym.Read().Results;
        results.Select(r => r.Outcome).ShouldBe([GymOutcome.Skipped, GymOutcome.Confirmed]);
        results[0].Why.ShouldNotBeNull().Key.ShouldBe("GymNoRoomHorizon");
        _mount.Stand.ShouldBe(Home);
    }

    [Fact]
    public void A_move_that_the_mount_refuses_ends_the_run_with_its_words()
    {
        Checked();
        _mount.OnMove = () => throw new InvalidOperationException("It is parked");

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Fault);

        _gym.Read().Why.ShouldNotBeNull().Figures.ShouldBe(["It is parked"]);
        _mount.Told.ShouldBe(["stop"]);
    }

    [Fact]
    public void A_move_that_fails_ends_the_run_with_its_words()
    {
        Checked();
        _mount.Fails = true;

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Fault);

        _gym.Read().Why.ShouldNotBeNull().Figures.ShouldBe(["It was given up"]);
        _mount.Moves.ShouldBe(1);
        _mount.Told.Last().ShouldBe("stop");
    }

    [Fact]
    public void A_move_that_ends_short_of_its_target_ends_the_run()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep) with { Tests = [new GymChoice(GymTest.Axis1Sweep, GymWay.Fast)] });
        Until(() => Far(_mount.Stand, Home) > 2, "the middle of a move");

        // Blocked there: the mount believes that the move is done.
        var at = _mount.Stand;
        _mount.Stand = at;

        Ends(GymEnd.NotMoving);
        _mount.Moves.ShouldBe(1);
    }

    [Fact]
    public void A_test_that_cannot_run_is_skipped()
    {
        _gym.CablesUnchanged();

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);

        var result = _gym.Read().Results.ShouldHaveSingleItem();
        result.Outcome.ShouldBe(GymOutcome.Skipped);
        result.Why.ShouldNotBeNull().Key.ShouldBe("GymNoRoomCables");
        _mount.Moves.ShouldBe(0);
    }

    // ---- The cable check ---------------------------------------------------------------------------------

    [Fact]
    public void A_cable_check_that_is_stopped_keeps_what_it_has()
    {
        Started(Want(GymTest.CableCheck));
        Until(() => _mount.Stand.Axis2Degrees > 94, "the first sweep to be near its end");

        _gym.Stop();
        Ends(GymEnd.Stopped);

        Cleared().IsClear(new(0, 3)).ShouldBeTrue();
        Cleared().IsClear(new(0, -3)).ShouldBeFalse();
    }

    [Fact]
    public void A_wider_range_is_saved_only_when_its_check_is_finished()
    {
        var wider = new GymRange(7, 7, 7, 7);
        Started(Want(GymTest.CableCheck) with { Wider = wider });
        Until(() => _mount.Stand.Axis2Degrees > 96.5, "the wider part");
        _gym.Stop();
        Ends(GymEnd.Stopped);
        _slot.Gym.Range.ShouldBe(new GymRange(5, 5, 5, 5));

        _mount.Stand = Home;
        Started(Want(GymTest.CableCheck) with { Wider = wider });
        Ends(GymEnd.Finished);

        _slot.Gym.Range.ShouldBe(wider);
        Cleared().IsClear(new(7, 7)).ShouldBeTrue();
    }

    [Fact]
    public void Saving_the_range_it_cleared_does_not_end_the_run()
    {
        _gym = new GymService(1, () => _slot, _mount, _files, range =>
        {
            _slot = _slot with { Gym = _slot.Gym with { Range = range } };
            _mount.Save("Gym.Range.Axis1Plus", "7");
            _gym.SettingsSaved();
        }, _monitor, _time);

        _gym.CablesUnchanged();
        Started(Want(GymTest.CableCheck, GymTest.Axis1Sweep) with { Wider = new GymRange(7, 7, 7, 7) });
        Ends(GymEnd.Finished);

        _gym.Read().Results.Select(r => r.Outcome).ShouldBe([GymOutcome.Completed, GymOutcome.Completed]);
    }

    // ---- To the starting place ---------------------------------------------------------------------------

    [Fact]
    public void The_trip_to_the_starting_place_asks_on_the_way_and_does_no_test()
    {
        _mount.Stand = new(90, 110);

        Started(Want(GymTest.Axis1Sweep) with { OnlyToOrigin = true });
        Asked(GymQuestion.StillClear);
        _gym.Answer(true);
        Ends(GymEnd.Finished);

        _mount.Stand.ShouldBe(Home);
        _gym.Read().Results.ShouldBeEmpty();
    }

    [Fact]
    public void A_no_on_the_trip_to_the_starting_place_ends_it_there()
    {
        _mount.Stand = new(90, 110);
        Started(Want() with { OnlyToOrigin = true });
        Asked(GymQuestion.StillClear);
        var moves = _mount.Moves;

        _gym.Answer(false);

        Ends(GymEnd.NotClear);
        // The way back is out of the range again, so it is not taken.
        _mount.Moves.ShouldBe(moves);
    }

    // ---- Marks -------------------------------------------------------------------------------------------

    [Fact]
    public void A_mark_has_the_axis_that_turns_its_way_and_its_speed()
    {
        Checked();
        _gym.MarkSpot(); // no run: nothing to mark
        Started(Want(GymTest.Axis1Sweep) with { Tests = [new GymChoice(GymTest.Axis1Sweep, GymWay.Fast)] });
        Until(() =>
        {
            _gym.MarkSpot();
            return _gym.Finished.IsCompleted;
        }, "the end");

        var marks = _files.Map().Marks;
        marks.ShouldNotBeEmpty();
        marks.ShouldAllBe(m => m.Axis == Axis.Axis1 && m.Loop == 1 && m.Width == m.Speed && m.Speed > 0);
        // 5 degrees out in 2.8 seconds. The clock may go on while the run reads it, so not every one is right.
        marks.ShouldContain(m => m.Positive && m.Degrees > 90 && Math.Abs(m.Speed - 5 / 2.8) < 0.05);
        marks.ShouldContain(m => !m.Positive);
    }

    // Whoever hears something presses a moment later, and the axis may stand still by then.
    [Fact]
    public void A_mark_made_between_two_moves_counts_for_the_move_just_made()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep, GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);

        var marks = _gym.MarkSpot();

        var mark = marks.ShouldHaveSingleItem();
        mark.Axis.ShouldBe(Axis.Axis1);
        mark.Degrees.ShouldBe(90, 0.1);
        mark.Width.ShouldBeGreaterThan(0);
        _gym.Stop();
        Ends(GymEnd.Stopped);
        _files.Map().Marks.ShouldBe(marks);
    }

    [Fact]
    public void Before_the_first_move_there_is_nothing_to_mark()
    {
        Checked();
        _gym.MarkSpot().ShouldBeEmpty();
        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);

        _gym.MarkSpot().ShouldBeEmpty();

        _gym.Answer(true);
        Ends(GymEnd.Finished);
    }

    [Fact]
    public void Marks_on_the_way_out_and_on_the_way_back_are_of_different_passes()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Until(() =>
        {
            _gym.MarkSpot();
            return _gym.Finished.IsCompleted;
        }, "the end");

        var marks = _files.Map().Marks;
        foreach (var pass in marks.GroupBy(m => m.Pass)) pass.Select(m => m.Positive).Distinct().Count().ShouldBe(1);
        // From the middle to one end, to the other end, and back to the middle.
        marks.Select(m => m.Pass).Distinct().Count().ShouldBe(3);
    }

    // ---- The gear map ------------------------------------------------------------------------------------

    [Fact]
    public void A_finished_run_has_used_the_degrees_of_its_plan()
    {
        Checked();
        var request = Want(GymTest.Axis1Sweep, GymTest.Axis2Sweep);
        var planned = new GearMap();
        var at = Home;
        foreach (var move in _gym.Preview(request).SelectMany(p => p.Moves))
        {
            planned.Turned(Axis.Axis1, at.Axis1Degrees, move.To.Axis1Degrees);
            planned.Turned(Axis.Axis2, at.Axis2Degrees, move.To.Axis2Degrees);
            at = move.To;
        }

        Started(request);
        Ends(GymEnd.Finished);

        var map = _gym.ReadMap();
        map.Axis1.Times.ShouldBe(planned.AllTimes(Axis.Axis1));
        map.Axis2.Times.ShouldBe(planned.AllTimes(Axis.Axis2));
        map.Axis1.Times.Count(t => t > 0).ShouldBe(10);
        map.Axis1.InReach.ShouldNotBeNull().Count(r => r).ShouldBe(10);
        map.Doubt.ShouldBe(GymMapDoubt.None);
        _gym.Runs().ShouldHaveSingleItem().Tests[1].Figures["Axis1Used"].ShouldBe(10);
    }

    [Fact]
    public void What_is_in_reach_follows_the_range_and_is_unknown_without_a_mount()
    {
        _gym.ReadMap().Axis1.InReach.ShouldNotBeNull().Count(r => r).ShouldBe(10);
        Range(8);
        _gym.ReadMap().Axis1.InReach.ShouldNotBeNull().Count(r => r).ShouldBe(16);
        _mount.Options = null;
        _gym.ReadMap().Axis1.InReach.ShouldBeNull();
    }

    [Fact]
    public void A_doubt_that_comes_during_a_run_is_on_the_map_it_saves_until_a_new_one_is_started()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Moved(2);

        _gym.MapMayBeOff(GymMapDoubt.Jumped);
        Ends(GymEnd.Finished);

        _gym.ReadMap().Doubt.ShouldBe(GymMapDoubt.Jumped);
        _gym.ReadMap().Axis1.Times.Sum().ShouldBeGreaterThan(0);
        _gym.NewMap();
        _gym.ReadMap().Doubt.ShouldBe(GymMapDoubt.None);
        _gym.ReadMap().Axis1.Times.Sum().ShouldBe(0);
    }

    [Fact]
    public void A_home_mark_that_is_off_puts_the_map_in_doubt()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep, GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);
        _gym.Answer(false);
        Asked(GymQuestion.GoOn);
        _gym.Answer(true);
        Ends(GymEnd.Finished);

        _gym.ReadMap().Doubt.ShouldBe(GymMapDoubt.Clutch);
    }

    [Fact]
    public void The_chart_follows_the_axes_and_stays_after_the_run()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);

        var trace = _gym.Trace();

        trace.Select(s => s.Seconds).ShouldBeInOrder();
        trace.Max(s => s.Axis1Degrees).ShouldBeGreaterThan(93);
        trace.Min(s => s.Axis1Degrees).ShouldBeLessThan(87);
        trace.ShouldAllBe(s => s.Axis2Degrees == 90 && s.Axis2Speed == 0);
        trace.Max(s => s.Axis1Speed).ShouldBeGreaterThan(0);
        // Another run begins another chart.
        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);
        _gym.Trace().ShouldAllBe(s => s.Axis1Degrees == 90);
    }

    // ---- Encoders ----------------------------------------------------------------------------------------

    [Fact]
    public void An_encoder_that_drifts_from_the_motor_counts_is_a_warning()
    {
        Checked();
        // Each time it is read axis 2 has slipped a little more.
        var slipped = 0.0;
        _mount.Encoders = at => new(at.Axis1Degrees + 7, at.Axis2Degrees + 359.9 + (slipped += 0.06));

        Started(Want(GymTest.Axis1Sweep) with { Loops = 4 });
        Ends(GymEnd.Finished);

        var results = _gym.Read().Results;
        // 0.06, 0.12, 0.18 and 0.24: a word at the second, which is more than a tenth, and the next a tenth after that.
        results.Select(r => r.Outcome).ShouldBe([GymOutcome.Completed, GymOutcome.Warn, GymOutcome.Completed, GymOutcome.Warn]);
        results[1].Why.ShouldNotBeNull().Key.ShouldBe("GymEncoderOffAxis2");
        results[3].Figures["Axis2EncoderOff"].ShouldBe(0.24, 0.001);
        results[3].Figures["Axis1EncoderOff"].ShouldBe(0, 0.001);
    }

    [Fact]
    public void Encoders_that_agree_are_shown_and_a_mount_without_them_has_no_such_figure()
    {
        Checked();
        _mount.Encoders = at => new(at.Axis1Degrees, at.Axis2Degrees);
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
        _gym.Read().Results[0].Outcome.ShouldBe(GymOutcome.Completed);
        _gym.Read().Results[0].Figures.ShouldContainKey("Axis1EncoderOff");

        _mount.Encoders = null;
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
        _gym.Read().Results[0].Figures.ShouldNotContainKey("Axis1EncoderOff");
    }

    [Fact]
    public void Encoders_that_cannot_be_read_do_not_end_the_run()
    {
        Checked();
        _mount.Encoders = _ => throw new TimeoutException("No answer");
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
        _gym.Read().Results[0].Outcome.ShouldBe(GymOutcome.Completed);
    }
}
