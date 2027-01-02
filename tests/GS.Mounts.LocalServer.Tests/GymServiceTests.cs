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
using GS.Mounts.Abstractions.Monitoring;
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
    // How long a question waits here.
    private static readonly TimeSpan Waits = TimeSpan.FromMinutes(1);
    private bool _pageThere = true;
    private bool _pageSeen = true;

    public GymServiceTests()
    {
        _mount = new FakeGymMount(_time) { Options = Options };
        _gym = new GymService(1, () => _slot, _mount, _files,
            range => _slot = _slot with { Gym = _slot.Gym with { Range = range } }, _monitor, _time, new GymOptions { Answer = Waits });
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
        /// <summary>Its positions are older and older, by 0.05 seconds each second, and up to date again every ten.</summary>
        public bool Later { get; set; }
        public long Looks => Interlocked.Read(ref _looks);
        public int Moves => Told.Count(t => t.StartsWith("move", StringComparison.Ordinal));

        private AxisPosition At => AtTime(time.GetUtcNow());

        private AxisPosition AtTime(DateTimeOffset now)
        {
            if (now >= _ends) return _to;
            if (now <= _begun) return _from;
            var part = (now - _begun) / (_ends - _begun);
            return new(_from.Axis1Degrees + (_to.Axis1Degrees - _from.Axis1Degrees) * part,
                _from.Axis2Degrees + (_to.Axis2Degrees - _from.Axis2Degrees) * part);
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
            {
                // All of one moment, however the clock goes on meanwhile: a timestamp of this clock is its time in ticks.
                var ticks = time.GetTimestamp();
                var now = new DateTimeOffset(ticks, TimeSpan.Zero);
                if (Later) ticks -= ticks % TimeSpan.FromSeconds(10).Ticks / 20;
                return Lost ? null : Base with { At = AtTime(new DateTimeOffset(ticks, TimeSpan.Zero)), Moving = now < _ends, Stops = _stops, ReadAt = ticks };
            }
        }

        public PointingOptions? InForce() => Options;

        public GymMotors Speeds { get; set; } = GymMotors.Usual;
        public GymMotors Motors() => Speeds;

        public GymPrint Print()
        {
            lock (Settings) return new(new Dictionary<string, string>(Settings));
        }

        public void Save(string name, string value)
        {
            lock (Settings) Settings[name] = value;
        }

        /// <summary>Called as a run that is being started takes hold of the mount.</summary>
        public Action? OnHold { get; set; }
        public IDisposable Hold()
        {
            OnHold?.Invoke();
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

        /// <summary>How much of a rate that it is told the mount keeps to.</summary>
        public double Holds { get; set; } = 1;
        public int Rates => Told.Count(t => t.StartsWith("rate", StringComparison.Ordinal));
        public int Rests => Told.Count(t => t.StartsWith("rest", StringComparison.Ordinal));
        /// <summary>The furthest from home that an axis was when it was stopped.</summary>
        public double Furthest { get; private set; }

        public void MoveAt(Axis axis, double degreesPerSecond)
        {
            Told.Enqueue(degreesPerSecond == 0 ? $"rest {axis}" : $"rate {axis} {degreesPerSecond:0.###}");
            lock (_gate)
            {
                _from = At;
                Furthest = Math.Max(Furthest, Far(_from, Home));
                // It goes on until it is told otherwise.
                var turns = degreesPerSecond * Holds * 1000;
                (_to, _begun, _ends) = degreesPerSecond == 0 ? (_from, default, default)
                    : (axis == Axis.Axis1 ? _from with { Axis1Degrees = _from.Axis1Degrees + turns }
                        : _from with { Axis2Degrees = _from.Axis2Degrees + turns },
                        time.GetUtcNow(), time.GetUtcNow() + TimeSpan.FromSeconds(1000));
            }
        }

        /// <summary>A stop from somewhere else.</summary>
        public void StopElsewhere() => Stop("other stop");
        public void StopNow()
        {
            InStop.Set();
            LetStop.Wait();
            Stop("stop");
        }

        public ManualResetEventSlim LetStop { get; } = new(true);
        public ManualResetEventSlim InStop { get; } = new();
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
        /// <summary>Called as tracking is switched on, before the mount knows of it.</summary>
        public Action? OnTracking { get; set; }
        public void SetTracking(bool on)
        {
            if (on) OnTracking?.Invoke();
            Told.Enqueue(on ? "tracking on" : "tracking off");
        }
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
        new(Page, [.. tests.Select(t => new GymChoice(t))], 1, Ready: true, Agreed: true);

    private void Started(GymRequest request) => _gym.Start(request).Select(r => r.Key).ShouldBeEmpty();

    // As after a cable check of an earlier session.
    private void Checked(int degrees = 5)
    {
        var area = new GymArea();
        for (var axis1 = -degrees; axis1 <= degrees; axis1++) area.Swept(axis1, -degrees, degrees);
        _files.Save(new GymCableRecord(_time.GetUtcNow().UtcDateTime, Home, AlignmentMode.GermanPolar, false, Home, area.Lines()));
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
    public void The_figures_of_a_test_grow_as_it_is_made_and_begin_again_with_the_next()
    {
        Checked();
        // What is told of the gear as each move of the first test begins.
        var used = new ConcurrentQueue<int>();
        _mount.OnMove = () =>
        {
            if (_gym.Read() is { TestNumber: 1, Loop: 1, Live: { } at }) used.Enqueue(at.Axis1.Used);
        };
        Started(Want(GymTest.Axis1Sweep, GymTest.Axis2Sweep) with { Loops = 2 });

        Until(() => _gym.Read().Live is { Axis1: { Turned: > 1, Fastest: > 0, Used: > 0 } }, "the first figures");
        var live = _gym.Read();
        if (live is { TestNumber: 1, Loop: 1, Live: { } first })
        {
            first.Axis2.Turned.ShouldBe(0, 0.01);
            first.Axis1.InReach.ShouldBe(10);
            first.Took.ShouldBeGreaterThan(TimeSpan.Zero);
        }
        Ends(GymEnd.Finished);

        _gym.Read().Live.ShouldBeNull();
        used.First().ShouldBe(0);
        used.Last().ShouldBeGreaterThan(0);
        var results = _gym.Read().Results;
        // From home to one end, to the other at least, and back.
        results[0].Figures["Axis1Turned"].ShouldBeGreaterThanOrEqualTo(19.5);
        results[0].Figures["Axis2Turned"].ShouldBe(0, 0.1);
        results[0].Figures["Axis1Fastest"].ShouldBeGreaterThan(0);
        results[1].Figures["Axis1Turned"].ShouldBe(0, 0.1);
        results[1].Figures["Axis1Fastest"].ShouldBe(0, 0.01);
        results[2].Figures["Axis1Turned"].ShouldBe(results[0].Figures["Axis1Turned"], 0.5);
    }

    [Fact]
    public void Every_move_is_told_to_the_session_log()
    {
        Checked();

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);

        var moves = _monitor.Entries.Where(e => e.Message.StartsWith("Gym|Move|", StringComparison.Ordinal)).ToList();
        moves.Count.ShouldBe(_mount.Moves);
        // The session log takes no data.
        moves.ShouldAllBe(e => e.Type == MonitorType.Information);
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
        _gym.WhyNot(Want(GymTest.Axis1Sweep) with { Ready = false })
            .ShouldHaveSingleItem().Key.ShouldBe("GymTickMissing");
        (_gym.Running, _mount.Told.Count, _mount.Held).ShouldBe((false, 0, false));

        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);
        _gym.WhyNot(Want(GymTest.Axis1Sweep)).ShouldHaveSingleItem().Key.ShouldBe("GymRunning");
    }

    [Fact]
    public void The_page_is_told_the_range_and_the_warnings()
    {
        _mount.Options = Options with { MinimumAltitudeDegrees = null };

        var state = _gym.Read();

        state.Range.ShouldBe(new GymRange(5, 5, 5, 5));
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

    [Fact]
    public void Until_the_cables_are_checked_only_their_check_can_come_first_and_then_nothing_asks_about_them()
    {
        _gym.Start(Want(GymTest.Axis1Sweep)).ShouldHaveSingleItem().Key.ShouldBe("GymCablesNotChecked");

        Started(Want(GymTest.CableCheck));
        Ends(GymEnd.Finished);

        // Nor after the next connection.
        _mount.Base = _mount.Base with { Connection = new object() };
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
    }

    [Fact]
    public void A_run_over_a_wide_range_goes_through_without_a_question_and_clears_all_of_it()
    {
        Range(150);
        Started(Want(GymTest.CableCheck, GymTest.Axis1Sweep));

        Until(() =>
        {
            _gym.Read().Question.ShouldBe(GymQuestion.None);
            return _gym.Finished.IsCompleted;
        }, "the run to end");

        _gym.Read().End.ShouldBe(GymEnd.Finished);
        // Though the check went only round its corners.
        _gym.Preview(Want(GymTest.CableCheck)).ShouldHaveSingleItem().Moves.ShouldBeEmpty();
    }

    [Fact]
    public void A_check_that_is_made_again_goes_everywhere_again()
    {
        Checked();
        // Nothing is left to look at otherwise.
        _gym.Preview(Want(GymTest.CableCheck)).ShouldHaveSingleItem().Moves.ShouldBeEmpty();
        var check = Want(GymTest.CableCheck) with { Afresh = true };
        _gym.Preview(check).ShouldHaveSingleItem().Moves.ShouldNotBeEmpty();

        Started(check);
        Moved();
        _gym.Stop();
        Ends(GymEnd.Stopped);

        Cleared().Lines().ShouldBeEmpty("what was known before does not hold any more");
        _gym.Read().CablesCheckedUtc.ShouldBeNull();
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
        var stopped = _gym.Read().Results.ShouldHaveSingleItem();
        stopped.Outcome.ShouldBe(GymOutcome.Stopped);
        // And it says how far it came.
        stopped.Figures[GymFigure.Move].ShouldBeInRange(2, stopped.Figures[GymFigure.Moves]);
        stopped.Figures["Axis1Turned"].ShouldBeGreaterThan(0);
        stopped.Figures[GymFigure.Seconds].ShouldBeGreaterThan(0);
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

    [Fact]
    public void The_time_left_in_a_test_falls_with_every_move()
    {
        Checked();
        var left = new SortedDictionary<int, TimeSpan>();
        Started(Want(GymTest.Axis1Sweep));
        Until(() =>
        {
            var run = _gym.Read();
            if (run.Move > 0 && run.Phase != GymPhase.Idle) left[run.Move] = run.Left;
            return _gym.Finished.IsCompleted;
        }, "the run to end");

        left.Count.ShouldBeGreaterThan(1);
        left.Values.Zip(left.Values.Skip(1)).ShouldAllBe(pair => pair.Second < pair.First);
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
    public void A_hidden_page_may_be_silent_and_the_run_goes_on()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep) with { Loops = 100 });
        Moved();

        _gym.Here(Page, visible: false);
        _pageThere = false;
        var (began, moves) = (_time.GetUtcNow(), _mount.Moves);
        Until(() => _time.GetUtcNow() - began > TimeSpan.FromMinutes(2), "two minutes");
        _gym.Running.ShouldBeTrue();
        _mount.Moves.ShouldBeGreaterThan(moves);

        // Seen again, it has to be heard from again.
        _gym.Here(Page, visible: true);
        Ends(GymEnd.PageLost);
    }

    [Fact]
    public void A_browser_that_goes_away_brakes_gently()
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
    public void A_question_that_nobody_answers_ends_the_run()
    {
        Checked();
        Started(Want(GymTest.HomeMark, GymTest.Axis1Sweep));
        Asked(GymQuestion.HomeMark);
        var (moves, began) = (_mount.Moves, _time.GetUtcNow());

        Ends(GymEnd.NotWatching);

        (_time.GetUtcNow() - began).ShouldBeGreaterThan(Waits - TimeSpan.FromSeconds(2));
        _mount.Moves.ShouldBe(moves);
        _mount.Told.Last().ShouldBe("brake");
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

        // Said at the next start, as the limits and what was checked may be in the wrong place.
        _gym.Read().CablesMoved.ShouldBe(GymMapDoubt.Clutch);
        Started(Want(GymTest.HomeMark, GymTest.Axis1Sweep));
        Asked(GymQuestion.HomeMark);
        _gym.Answer(false);
        Asked(GymQuestion.GoOn);
        _gym.Answer(false);
        Ends(GymEnd.Stopped);
    }

    // ---- Steady moves ------------------------------------------------------------------------------------

    private void Crawl(double speed, int range = 30)
    {
        Range(range);
        Checked(range);
        Started(Want() with
        {
            Tests = [new GymChoice(GymTest.SlowCrawl, Values: new GymValues { Axis = Axis.Axis1, From = -5, To = 5, Speed = speed })]
        });
    }

    private void Crawling() => Until(() => _mount.Rates > 0 && Far(_mount.Stand, Home) < 3, "the middle of a steady move");

    [Fact]
    public void A_steady_move_is_braked_at_its_end_and_goes_back()
    {
        Crawl(0.5);
        Ends(GymEnd.Finished);

        _mount.Told.Where(t => t.StartsWith('r')).ShouldBe(["rate Axis1 0.5", "rest Axis1", "rate Axis1 -0.5", "rest Axis1"]);
        _mount.Furthest.ShouldBeInRange(5, 7.5);
        var result = _gym.Read().Results.ShouldHaveSingleItem();
        result.Outcome.ShouldBe(GymOutcome.Completed);
        result.Figures["Axis1Turned"].ShouldBeGreaterThan(28);
        Far(_mount.Stand, Home).ShouldBe(0, 0.01);
    }

    [Fact]
    public void A_steady_move_without_room_to_run_on_is_not_made()
    {
        // 5 degrees, and 16.5 more.
        Crawl(3.3, range: 20);
        Ends(GymEnd.Finished);

        _mount.Rates.ShouldBe(0);
        var result = _gym.Read().Results.ShouldHaveSingleItem();
        result.Outcome.ShouldBe(GymOutcome.Skipped);
        var why = result.Why.ShouldNotBeNull();
        (why.Key, why.Figures[0], why.Figures[1]).ShouldBe(("GymValueSection", -3, 3));
    }

    [Fact]
    public void A_range_made_smaller_since_it_was_planned_stops_a_steady_move_before_it_begins()
    {
        Crawl(0.5);
        Until(() => _mount.Moves > 0, "the way to where it begins");
        _mount.Options = Options with { MinimumAltitudeDegrees = 89 };

        Ends(GymEnd.PastLimit);
        _mount.Rates.ShouldBe(0);
    }

    [Fact]
    public void A_computer_held_up_for_two_seconds_keeps_a_steady_move_within_its_room()
    {
        Crawl(3.3);
        // The run has looked, and is waiting for the clock, when two seconds pass at once.
        Until(() => _mount.Rates == 1 && _mount.Stand.Axis1Degrees - Home.Axis1Degrees > 3.5, "near the end of a steady move");
        _time.Advance(TimeSpan.FromSeconds(2));
        Ends(GymEnd.Finished);

        _mount.Furthest.ShouldBeInRange(9, 5 + 16.5);
    }

    private void Late()
    {
        var (rates, rests) = (_mount.Rates, _mount.Rests);
        _mount.Base = _mount.Base with { Stale = true };
        Until(() => _mount.Rests > rests, "the brake");
        _mount.Rates.ShouldBe(rates);
        _mount.Base = _mount.Base with { Stale = false };
    }

    [Fact]
    public void A_late_position_brakes_a_steady_move_at_once_and_it_goes_on_with_the_rest()
    {
        Crawl(0.5);
        Crawling();
        Late();
        Ends(GymEnd.Finished);

        _mount.Told.ShouldNotContain("stop");
        _mount.Rates.ShouldBe(3);
        _gym.Read().Results.ShouldHaveSingleItem().Outcome.ShouldBe(GymOutcome.Completed);
    }

    [Fact]
    public void A_steady_move_braked_three_times_ends_the_run()
    {
        Crawl(0.25);
        Crawling();
        for (var time = 1; time <= 3; time++)
        {
            Until(() => _mount.Rates == time, "the move to go on");
            Late();
        }
        Ends(GymEnd.Stale);

        _mount.Rates.ShouldBe(3);
        _mount.Told.Last().ShouldBe("stop");
    }

    [Theory]
    [InlineData("stop", GymEnd.Stopped)]
    [InlineData("other stop", GymEnd.Stopped)]
    [InlineData("other client", GymEnd.OtherClient)]
    [InlineData("page closed", GymEnd.PageLeft)]
    [InlineData("page lost", GymEnd.PageLost)]
    [InlineData("sleep", GymEnd.Slept)]
    [InlineData("tab off", GymEnd.TabOff)]
    [InlineData("closing", GymEnd.Closing)]
    [InlineData("setting", GymEnd.SettingChanged)]
    [InlineData("limit", GymEnd.PastLimit)]
    [InlineData("fault", GymEnd.Fault)]
    public void Whatever_ends_a_run_stops_a_steady_move(string what, GymEnd how)
    {
        Crawl(0.5);
        Crawling();
        switch (what)
        {
            case "stop": _gym.Stop(); break;
            case "other stop": _mount.StopElsewhere(); break;
            case "other client": _mount.Base = _mount.Base with { OtherClient = true }; break;
            case "page closed": _gym.Left(Page); break;
            case "page lost": _pageThere = false; break;
            case "sleep": _gym.End(GymEnd.Slept); break;
            case "tab off": _gym.End(GymEnd.TabOff); break;
            case "closing": _gym.End(GymEnd.Closing); break;
            case "setting": _mount.Save("Limits", "b"); _gym.SettingsSaved(); break;
            case "limit": _mount.Options = Options with { MinimumAltitudeDegrees = 89 }; break;
            case "fault": _mount.Base = _mount.Base with { Fault = "Blocked" }; break;
            default: throw new ArgumentOutOfRangeException(nameof(what), what, null);
        }
        // It is seen to on a thread of its own, which the clock of the test is not to outrun.
        if (what == "setting") SpinWait.SpinUntil(() => _mount.Told.Contains("stop"), TimeSpan.FromSeconds(30)).ShouldBeTrue();

        Ends(how);

        _mount.Rates.ShouldBe(1);
        _mount.Told.Last().ShouldBe(GymWatch.IsMild(how) ? "brake" : "stop");
        _mount.Info()!.Moving.ShouldBeFalse();
    }

    [Fact]
    public void A_steady_move_at_less_than_half_its_speed_ends_the_run()
    {
        _mount.Holds = 0.4;
        Crawl(0.5);

        Ends(GymEnd.NotMoving);
        _mount.Told.Last().ShouldBe("stop");
    }

    // ---- The motors --------------------------------------------------------------------------------------

    private GymTestRecord Done(GymTest test, GymValues? values = null, int range = 40)
    {
        Range(range);
        Checked(range);
        Started(Want() with { Tests = [new GymChoice(test, Values: values)] });
        Ends(GymEnd.Finished);
        Far(_mount.Stand, Home).ShouldBe(0, 0.01);
        return _gym.Read().Results.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(1, GymOutcome.Pass)]
    [InlineData(0.95, GymOutcome.Warn)]
    [InlineData(0.9, GymOutcome.Fail)]
    public void The_ladder_measures_what_the_mount_does(double holds, GymOutcome outcome)
    {
        _mount.Holds = holds;
        _mount.Speeds = new([0.1, 1, 3], 4);
        _mount.Base = _mount.Base with { Volts = 12.3 };

        var result = Done(GymTest.SpeedLadder, new GymValues { Axis = Axis.Axis2 });

        result.Outcome.ShouldBe(outcome, result.Why?.ToString());
        foreach (var rate in (double[])[0.1, 1, 3])
        {
            result.Figures[GymFigure.At(Axis.Axis2, GymFigure.Speed, rate)].ShouldBe(rate * holds, rate * 0.01);
            result.Figures[GymFigure.At(Axis.Axis2, GymFigure.Speed, -rate)].ShouldBe(rate * holds, rate * 0.01);
        }
        result.Figures[GymFigure.Volts].ShouldBe(12.3);
    }

    [Fact]
    public void A_position_counts_from_when_it_was_read_and_not_from_when_it_came()
    {
        _mount.Later = true;
        _mount.Speeds = new([1, 2], 4);

        // By when they came, it would seem to be 5% slow.
        var result = Done(GymTest.SpeedLadder, new GymValues { Axis = Axis.Axis2 });

        result.Outcome.ShouldBe(GymOutcome.Pass, result.Why?.ToString());
        result.Figures[GymFigure.At(Axis.Axis2, GymFigure.Speed, 1)].ShouldBe(1, 0.01);
    }

    [Fact]
    public void Stopping_is_set_beside_the_last_run_with_the_same_settings()
    {
        var values = new GymValues { Axis = Axis.Axis1 };
        // This mount stands at once: what is measured is that nothing is added to it. If the clock goes on just as it is
        // told to stop, it does turn on, so one go that shows it will do.
        var stop = GymFigure.At(Axis.Axis1, GymFigure.Stop, 1);
        var first = Done(GymTest.StoppingDistance, values);
        var least = first.Figures[stop];
        for (var attempt = 1; attempt < 5 && least > 0.02; attempt++)
        {
            // Another setting, so that it is not set beside the one before.
            _mount.Save("Pec", $"go {attempt}");
            first = Done(GymTest.StoppingDistance, values);
            least = Math.Min(least, first.Figures[stop]);
        }
        least.ShouldBeLessThanOrEqualTo(0.02);
        first.Figures.ShouldNotContainKey(GymFigure.At(Axis.Axis1, GymFigure.StopBefore, 1));

        Done(GymTest.StoppingDistance, values).Figures.ShouldContainKey(GymFigure.At(Axis.Axis1, GymFigure.StopBefore, 1));

        _mount.Save("Pec", "b");
        Done(GymTest.StoppingDistance, values).Figures.ShouldNotContainKey(GymFigure.At(Axis.Axis1, GymFigure.StopBefore, 1));
    }

    [Theory]
    [InlineData(GymTest.OneSection, GymFigure.Times, 5)]
    [InlineData(GymTest.Reversals, GymFigure.Times, 10)]
    [InlineData(GymTest.StartsAndStops, GymFigure.Times, 10)]
    [InlineData(GymTest.WormTurns, "Axis1WormTurns", 20)]
    public void The_others_are_completed_and_say_what_was_done(GymTest test, string figure, double count)
    {
        _mount.Speeds = GymMotors.Usual with { Worm1Degrees = 2 };

        var result = Done(test, GymValues.For(test) with { Axis = Axis.Axis1 });

        (result.Outcome, result.Figures[figure]).ShouldBe((GymOutcome.Completed, count));
    }

    [Fact]
    public void A_long_run_that_keeps_its_speed_passes()
    {
        var result = Done(GymTest.Endurance, new GymValues { Axis = Axis.Axis1, Speed = 2, Minutes = 1 });

        result.Outcome.ShouldBe(GymOutcome.Pass, result.Why?.ToString());
        result.Figures["Axis1Mean"].ShouldBe(2, 0.02);
    }

    [Fact]
    public void Each_marked_place_is_listed_once_with_the_section_around_it_and_the_newest_first()
    {
        Range(30);
        _gym.Spots().ShouldBeEmpty();
        var began = _time.GetUtcNow().UtcDateTime;
        GymMark At(Axis axis, double degrees, int minute) => new(axis, degrees, 1, true, 1, 1, began.AddMinutes(minute));
        var map = new GearMap();
        // The middle of what is marked is half a degree behind. The last is further out than the range goes.
        foreach (var mark in (GymMark[])[At(Axis.Axis2, 95, 1), At(Axis.Axis1, 80.5, 3), At(Axis.Axis2, 99, 3), At(Axis.Axis2, 96, 4), At(Axis.Axis1, 150.5, 5)])
            map.Mark(mark);
        _files.Save(map);

        _gym.Spots().ShouldBe(
        [
            new(Axis.Axis1, 60, 1, began.AddMinutes(5), null),
            new(Axis.Axis2, 5, 2, began.AddMinutes(4), new GymValues { Axis = Axis.Axis2, From = -5, To = 15 }),
            new(Axis.Axis2, 8.5, 1, began.AddMinutes(3), new GymValues { Axis = Axis.Axis2, From = -2, To = 18 }),
            new(Axis.Axis1, -10, 1, began.AddMinutes(3), new GymValues { Axis = Axis.Axis1, From = -20, To = 0 })
        ], ignoreOrder: true);
        _gym.Spots().Select(s => s.Utc).ShouldBeInOrder(SortDirection.Descending);

        // All the marks of that place, and not the one of the other axis that was made at the same moment.
        _gym.Remove(_gym.Spots().Single(s => s.Times == 2));
        _gym.Remove(_gym.Spots().Single(s => s.Degrees == 8.5));
        _gym.Spots().Select(s => (s.Axis, s.Degrees)).ShouldBe([(Axis.Axis1, 60), (Axis.Axis1, -10)]);
        _files.Map().Marks.Count.ShouldBe(2);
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
        // It is seen to on a thread of its own, which the clock of the test is not to outrun.
        SpinWait.SpinUntil(() => _mount.Told.Contains("stop"), TimeSpan.FromSeconds(30)).ShouldBeTrue();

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

        // The stop has begun, and is held up. Without waiting for it the clock of the test could outrun its thread.
        _mount.InStop.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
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
    public void The_time_a_busy_computer_takes_to_send_a_move_is_not_taken_for_an_axis_that_stands_still()
    {
        Checked();
        // Longer than an axis told to move may stand still.
        var late = false;
        _mount.OnMove = () =>
        {
            if (late) return;
            late = true;
            _time.Advance(GymWatch.StandsStill + TimeSpan.FromSeconds(1));
        };

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);

        late.ShouldBeTrue();
    }

    // Near the end of the first move, with the clock at a stand.
    private int NearlyMoved()
    {
        Checked();
        Started(Want(GymTest.Axis1Sweep));
        Until(() => Far(_mount.Stand, Home) > 2, "the end of a move");
        return _mount.Moves;
    }

    [Fact]
    public void A_position_that_comes_late_is_waited_for_and_nothing_is_sent_meanwhile()
    {
        var moves = NearlyMoved();

        // For less than the run waits, whatever the clock has done between two looks, and until the move is over.
        _mount.Base = _mount.Base with { Stale = true };
        var looks = _mount.Looks;
        Until(() => _mount.Looks >= looks + 4, "a few looks");
        _gym.Running.ShouldBeTrue();
        _mount.Moves.ShouldBe(moves);

        _mount.Base = _mount.Base with { Stale = false };
        Ends(GymEnd.Finished);
        _mount.Told.ShouldNotContain("stop");
    }

    [Fact]
    public void A_position_that_stays_too_old_ends_the_run()
    {
        var moves = NearlyMoved();

        _mount.Base = _mount.Base with { Stale = true };
        Ends(GymEnd.Stale);

        _mount.Moves.ShouldBe(moves);
        _mount.Told.Last().ShouldBe("stop");
    }

    private string Said(string what) =>
        _monitor.Entries.Last(e => e.Message.StartsWith("Gym|" + what, StringComparison.Ordinal)).Message;

    [Fact]
    public void A_run_says_how_well_the_computer_kept_up()
    {
        NearlyMoved();
        _mount.Base = _mount.Base with { Age = TimeSpan.FromSeconds(0.7), Stale = true };
        var looks = _mount.Looks;
        Until(() => _mount.Looks >= looks + 2, "a look");
        _mount.Base = _mount.Base with { Age = TimeSpan.FromSeconds(0.1), Stale = false };
        Ends(GymEnd.Finished);

        Said("Pace").ShouldContain("oldest position 700 ms");
        Said("Pace").ShouldContain("waited 1");
    }

    [Fact]
    public void A_run_says_how_long_it_was_held_up()
    {
        Checked();
        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);
        // Two seconds at once, again if the run was not waiting for the clock just then. Any wait that ends was held up.
        var looks = _mount.Looks;
        for (var go = 0; go < 25 && _mount.Looks == looks; go++)
        {
            _gym.Here(Page, true);
            _time.Advance(TimeSpan.FromSeconds(2));
            SpinWait.SpinUntil(() => _mount.Looks != looks, TimeSpan.FromSeconds(1));
        }
        _gym.Answer(true);
        Ends(GymEnd.Finished);

        var longest = int.Parse(Said("Pace").Split("longest beat ")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        longest.ShouldBeGreaterThanOrEqualTo(2000);
    }

    [Fact]
    public async Task A_stop_says_how_long_it_took()
    {
        Checked();
        Started(Want(GymTest.HomeMark));
        Asked(GymQuestion.HomeMark);
        _mount.LetStop.Reset();
        var stop = Task.Run(_gym.Stop);
        _mount.InStop.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        _time.Advance(TimeSpan.FromSeconds(1.5));
        _mount.LetStop.Set();
        await stop.WaitAsync(TimeSpan.FromSeconds(30));

        Ends(GymEnd.Stopped);
        Said("Stop").ShouldBe("Gym|Stop|told after 1500 ms");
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
        // A cable check that was stopped early on: no room was cleared but where the mount stands.
        var area = new GymArea();
        area.Swept(0, 0, 0);
        _files.Save(new GymCableRecord(DateTime.UtcNow, Home, AlignmentMode.GermanPolar, false, Home, area.Lines()));

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);

        var result = _gym.Read().Results.ShouldHaveSingleItem();
        result.Outcome.ShouldBe(GymOutcome.Skipped);
        result.Why.ShouldNotBeNull().Key.ShouldBe("GymNoRoomCables");
        _mount.Moves.ShouldBe(0);
    }

    // ---- At the very start and the very end --------------------------------------------------------------

    [Theory]
    [InlineData(GymEnd.TabOff)]
    [InlineData(GymEnd.Stopped)]
    public void An_end_that_comes_while_a_run_is_started_is_not_lost(GymEnd how)
    {
        Checked();
        _mount.OnHold = () => _gym.End(how);

        Started(Want(GymTest.Axis1Sweep));
        Ends(how);

        _mount.Moves.ShouldBe(0);
        // And it is not kept for the next one.
        _mount.OnHold = null;
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
    }

    [Fact]
    public void A_stop_while_the_last_result_is_worked_out_leaves_tracking_off()
    {
        Checked();
        _mount.Base = _mount.Base with { Tracking = true };
        _mount.Encoders = at =>
        {
            // At the start of the run nothing has moved yet.
            if (_mount.Moves > 0) _mount.StopElsewhere();
            return at;
        };

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Stopped);

        _mount.Told.ShouldNotContain("tracking on");
    }

    [Fact]
    public void A_stop_just_before_tracking_goes_on_again_stops_the_mount_after_it()
    {
        Checked();
        _mount.Base = _mount.Base with { Tracking = true };
        _mount.OnTracking = _mount.StopElsewhere;

        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Stopped);

        _mount.Told.SkipWhile(t => t != "tracking on").ShouldContain("stop");
    }

    // ---- The cable check ---------------------------------------------------------------------------------

    // The stop may have been for a cable that was caught on the last sweep, and have come a moment late.
    [Fact]
    public void A_cable_check_that_is_stopped_keeps_all_but_its_last_sweeps()
    {
        Started(Want(GymTest.CableCheck));
        Until(() => _mount.Stand.Axis1Degrees > Home.Axis1Degrees + 2, "the first sweep to be over");
        Cleared().Lines().ShouldBeEmpty();
        Until(() => _mount.Stand.Axis1Degrees < Home.Axis1Degrees - 2, "the second to be over");

        _gym.Stop();
        Ends(GymEnd.Stopped);

        Cleared().IsClear(new(0, 5)).ShouldBeTrue();
        Cleared().IsClear(new(5, 0)).ShouldBeFalse();
        Cleared().IsClear(new(-5, 0)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(GymMapDoubt.Synced)]
    [InlineData(GymMapDoubt.Jumped)]
    [InlineData(GymMapDoubt.AutoHome)]
    [InlineData(GymMapDoubt.Clutch)]
    public void A_shifted_position_is_said_until_the_cables_are_checked_again_and_stops_nobody(GymMapDoubt why)
    {
        Checked();
        _gym.Read().CablesMoved.ShouldBe(GymMapDoubt.None);

        _gym.MapMayBeOff(why);

        _gym.Read().CablesMoved.ShouldBe(why);
        Started(Want(GymTest.Axis1Sweep));
        Ends(GymEnd.Finished);
        _gym.Read().CablesMoved.ShouldBe(why);
        Started(Want(GymTest.CableCheck) with { Afresh = true });
        Ends(GymEnd.Finished);
        _gym.Read().CablesMoved.ShouldBe(GymMapDoubt.None);
    }

    [Fact]
    public void That_a_mount_was_not_parked_is_not_said_of_the_cables()
    {
        Checked();

        _gym.MapMayBeOff(GymMapDoubt.NotParked);

        _gym.Read().CablesMoved.ShouldBe(GymMapDoubt.None);
    }

    [Fact]
    public void A_shift_during_the_check_is_said_after_it()
    {
        Started(Want(GymTest.CableCheck));
        Moved(3);

        _gym.MapMayBeOff(GymMapDoubt.Clutch);
        Ends(GymEnd.Finished);

        _gym.Read().CablesMoved.ShouldBe(GymMapDoubt.Clutch);
    }

    // ---- To the starting place ---------------------------------------------------------------------------

    [Fact]
    public void A_run_from_elsewhere_goes_to_the_starting_place_and_then_does_its_tests_and_ends_there()
    {
        Checked();
        // Near enough that it could go back there.
        _mount.Stand = new(90, 94);

        Started(Want(GymTest.Axis1Sweep) with { ToOriginFirst = true });
        Ends(GymEnd.Finished);

        _mount.Stand.ShouldBe(Home);
        _gym.Read().Results.ShouldHaveSingleItem().Outcome.ShouldBe(GymOutcome.Completed);
        _files.Runs().ShouldHaveSingleItem().Tests.ShouldHaveSingleItem().Choice.Test.ShouldBe(GymTest.Axis1Sweep);
    }

    [Fact]
    public void A_stop_on_the_way_to_the_starting_place_begins_no_test_and_leaves_no_run()
    {
        Checked();
        _mount.Stand = new(90, 110);

        Started(Want(GymTest.Axis1Sweep) with { ToOriginFirst = true });
        Moved();
        var test = _gym.Read().Test;
        _gym.Stop();
        Ends(GymEnd.Stopped);

        test.ShouldBeNull();
        _mount.Stand.ShouldNotBe(Home);
        _gym.Read().Results.ShouldBeEmpty();
        _files.Runs().ShouldBeEmpty("no test was begun");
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

    // ---- What is kept ------------------------------------------------------------------------------------

    [Fact]
    public void A_doubt_is_kept_with_the_map_and_goes_only_with_a_new_one()
    {
        // Nothing is on it, so there is nothing to line up.
        _files.MapMayBeOff(GymMapDoubt.Jumped);
        _files.Map().Doubt.ShouldBe(GymMapDoubt.None);
        var map = new GearMap();
        map.Turned(Axis.Axis1, 90, 95);
        _files.Save(map);

        _files.MapMayBeOff(GymMapDoubt.Jumped);

        _files.Map().Doubt.ShouldBe(GymMapDoubt.Jumped);
        _files.Map().Times(Axis.Axis1, 92).ShouldBe(1);
        // A run that began before it saves its map.
        _files.Save(map);
        _files.Map().Doubt.ShouldBe(GymMapDoubt.Jumped);
        _files.Save(new GearMap());
        _files.Save(map);
        _files.Map().Doubt.ShouldBe(GymMapDoubt.None);
    }
}
