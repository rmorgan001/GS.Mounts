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
using System.Globalization;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using Shouldly;
using Xunit.Abstractions;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>
/// The two lines the log has of a limit that stops the mount: what happened, and where it came to rest.
/// </summary>
public sealed class LimitLogTests(ITestOutputHelper output)
{
    private const double Step = 0.5;
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);
    private static readonly LimitPark Safe = new("Safe", new AxisPosition(90, 60));

    // The lines, taken apart. A handler runs on the thread that writes, which with a park may not be the test's.
    private sealed class Lines
    {
        private readonly ConcurrentQueue<(LayerNote Note, TimeSpan At)> _notes = new();

        public Lines(LayerHarness h)
        {
            var start = h.Clock.GetTimestamp();
            h.Layer.Noted += (_, note) =>
            {
                if (note.Message.StartsWith("Limit:", StringComparison.Ordinal))
                    _notes.Enqueue((note, h.Clock.GetElapsedTime(start, h.Clock.GetTimestamp())));
            };
        }

        public LayerNote[] Notes => [.. _notes.Select(n => n.Note)];

        public int Rests => Notes.Count(n => n.Method == "LimitRest");

        // Both lines of one stop, and the time from the one to the other. Waited for: with a park the second is written
        // by the park's thread, which may not have done so when the mount is seen to be parked.
        public (Fields Stop, Fields AtRest, TimeSpan Between) Both(ITestOutputHelper output)
        {
            SpinWait.SpinUntil(() => _notes.Count >= 2, Limit);
            var notes = _notes.ToArray();
            foreach (var (note, _) in notes) output.WriteLine(note.Message);
            notes.Select(n => (n.Note.Method, n.Note.Level, n.Note.OfMount)).ShouldBe(
                [("LimitStop", NoteLevel.Warning, false), ("LimitRest", NoteLevel.Warning, false)]);
            return (new(notes[0].Note.Message), new(notes[1].Note.Message), notes[1].At - notes[0].At);
        }
    }

    private sealed class Fields
    {
        private readonly (string Name, string Value)[] _all;

        public Fields(string line) => _all = [.. line.Split(" | ").Select(field =>
        {
            var parts = field.Split(": ", 2);
            parts.Length.ShouldBe(2, $"a field with no name in: {line}");
            return (parts[0], parts[1]);
        })];

        public string[] Names => [.. _all.Select(f => f.Name)];

        public string this[string name] => _all.Single(f => f.Name == name).Value;

        // The first, of a field with several.
        public double Number(string name) =>
            double.Parse(this[name].Split(',', ' ')[0], CultureInfo.InvariantCulture);
    }

    private static readonly string[] StopFields =
    [
        "Limit", "Setting", "Allowance", "Past", "Axes", "HourAngle", "Altitude", "Side", "Before", "By", "Asked",
        "Done"
    ];

    // A German mount that may go 5 degrees past the meridian in the east and 12 in the west.
    private static LayerHarness German(
        double latitude = 44, Func<PointingOptions, PointingOptions>? more = null, double allowance = 0) =>
        Harness(GotoSide.KeepCurrent, latitude, margin: 0, trackingLimit: allowance, more: o =>
        {
            var options = o with
            {
                Geometry = o.Geometry with { HourAngleLimitEastDegrees = 5, HourAngleLimitWestDegrees = 12 }
            };
            return more?.Invoke(options) ?? options;
        });

    // Axis 1 may turn 100 degrees either way, and axis 2 from -10 to 80.
    private static LayerHarness Fork(double lowest = -90, AlignmentMode mode = AlignmentMode.Polar) =>
        new(mode, slot: s => s with
        {
            AxisTravel = new(100, -10, 80), Limits = new LimitSettings(lowest, 20, 20)
        });

    // Stands the mount and switches tracking on, for whoever asks.
    private static void Track(LayerHarness h, AxisPosition from, string caller = "Page")
    {
        h.Layer.ReSyncToPark(from);
        using (Caller.Named(caller)) h.Layer.Tracking = true;
    }

    // A tenth of a degree short of one of the limits, counterweight up, and tracking towards it. Tracking goes west by
    // itself; told to follow something that moves east faster than the sky goes west, the mount goes the other way.
    private static void TrackTowards(LayerHarness h, bool east, string caller = "Page")
    {
        Track(h, Up(h, (east ? -4.9 : 11.9) / 15), caller);
        if (east) h.Layer.RightAscensionRate = 11;
    }

    // Tracking, half a degree past the limit in the west: the second look at it stops the mount.
    private static void TrackPastTheWest(LayerHarness h, string caller = "Page") =>
        Track(h, Up(h, 12.5 / 15), caller);

    private static void Move(LayerHarness h, Axis axis, double rate, string caller)
    {
        using (Caller.Named(caller)) h.Layer.MoveAxis(axis, rate);
    }

    // What a place reads as, and how far past the hour angle limits it is.
    private static string Axes(AxisPosition at) =>
        FormattableString.Invariant($"{at.Axis1Degrees:F4}, {at.Axis2Degrees:F4}");

    private static double PastHourAngle(LayerHarness h, AxisPosition at) =>
        h.Geometry.PastHourAngleLimit(at.Axis1Degrees);

    private static string Four(double value) => value.ToString("F4", CultureInfo.InvariantCulture);

    // Lets time pass until a limit has stopped the mount, noting where it stood at each look.
    private static List<(AxisPosition At, DateTime Utc)> ElapseToTheStop(LayerHarness h, double step = Step)
    {
        var looks = new List<(AxisPosition At, DateTime Utc)>();
        while (h.Faults.Count == 0 && looks.Count < 1000)
        {
            h.Clock.Advance(step);
            looks.Add((h.Position(), h.Clock.Time.GetUtcNow().UtcDateTime));
            h.Layer.Update();
        }
        h.Faults.ShouldHaveSingleItem().ShouldContain("limit was passed");
        return looks;
    }

    private static string Before((AxisPosition At, DateTime Utc) look) =>
        $"{Axes(look.At)} at {look.Utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)}";

    // The first line as the test itself measures the mount, for a German mount stopped at an hour angle limit.
    private static void IsOfTheStop(LayerHarness h, Fields stop, List<(AxisPosition At, DateTime Utc)> looks)
    {
        var at = looks[^1].At;
        var app = h.Geometry.MountToApp(at);
        stop.Names.ShouldBe(StopFields);
        stop["Axes"].ShouldBe(Axes(at));
        stop["Past"].ShouldBe(Four(PastHourAngle(h, at)));
        stop.Number("Past").ShouldBeGreaterThan(0);
        stop["HourAngle"].ShouldBe(Four(h.Layer.Meridian(at)!.HourAngleHours) + " h");
        stop["Altitude"].ShouldBe(Four(h.Geometry.ToHorizontal(app).AltitudeDegrees));
        stop["Side"].ShouldBe($"pier{h.Geometry.SideOfPier(app)}");
        stop["Before"].ShouldBe(Before(looks[^2]));
    }

    private static void IsOfTheRest(LayerHarness h, Fields rest, TimeSpan took, string side)
    {
        rest.Names.ShouldBe(["Limit", "Axes", "Past", "Took"]);
        rest["Limit"].ShouldBe($"{side} hour angle, at rest");
        rest["Axes"].ShouldBe(Axes(h.Position()));
        rest["Past"].ShouldBe(Four(PastHourAngle(h, h.Position())));
        took.ShouldBeGreaterThan(TimeSpan.Zero);
        rest["Took"].ShouldBe(took.TotalSeconds.ToString("F3", CultureInfo.InvariantCulture) + " s");
    }

    [Theory]
    [InlineData(44, false)]
    [InlineData(44, true)]
    [InlineData(-44, false)]
    [InlineData(-44, true)]
    public void A_stop_while_tracking_has_both_lines(double latitude, bool east)
    {
        using var h = German(latitude);
        var lines = new Lines(h);
        TrackTowards(h, east);

        var looks = ElapseToTheStop(h);
        h.Elapse(5);

        var side = east ? "east" : "west";
        var (stop, rest, between) = lines.Both(output);
        IsOfTheStop(h, stop, looks);
        (stop["Limit"], stop["Setting"], stop["Allowance"]).ShouldBe(
            ($"{side} hour angle passed", east ? "5" : "12", "0"));
        (stop["By"], stop["Asked"], stop["Done"]).ShouldBe(("Tracking", "Page", "stopped"));
        IsOfTheRest(h, rest, between, side);
    }

    [Theory]
    [InlineData(44, 2, "west")]
    [InlineData(44, -2, "east")]
    [InlineData(-44, 2, "east")]
    [InlineData(-44, -2, "west")]
    public void A_stop_during_a_move_has_both_lines(double latitude, double degreesPerSecond, string side)
    {
        using var h = German(latitude);
        h.Layer.MoveAxis(Axis.Axis2, -2);
        h.Elapse(5);
        h.Layer.MoveAxis(Axis.Axis2, 0);
        var lines = new Lines(h);
        Move(h, Axis.Axis1, degreesPerSecond, "Ascom|7");

        var looks = ElapseToTheStop(h, 0.25);
        h.Elapse(5, 0.25);

        var (stop, rest, between) = lines.Both(output);
        IsOfTheStop(h, stop, looks);
        (stop["Limit"], stop["Setting"], stop["Allowance"]).ShouldBe(
            ($"{side} hour angle passed", side == "east" ? "5" : "12", "0"));
        (stop["By"], stop["Asked"], stop["Done"]).ShouldBe(
            (FormattableString.Invariant($"Move {degreesPerSecond}, 0"), "Ascom|7", "stopped"));
        IsOfTheRest(h, rest, between, side);
    }

    [Theory]
    [InlineData("Page", "Ascom|7", "Page, Ascom|7")]
    [InlineData("Page", "Page", "Page")]
    public void Two_axes_moved_name_whoever_moved_them(string first, string second, string asked)
    {
        using var h = German();
        var lines = new Lines(h);
        Move(h, Axis.Axis1, 2, first);
        Move(h, Axis.Axis2, -0.5, second);

        ElapseToTheStop(h, 0.25);
        h.Elapse(5);

        var (stop, _, _) = lines.Both(output);
        (stop["Limit"], stop["By"], stop["Asked"]).ShouldBe(("west hour angle passed", "Move 2, -0.5", asked));
    }

    [Fact]
    public void Tracking_past_a_limit_during_a_nudge_is_put_down_to_tracking()
    {
        using var h = German();
        var lines = new Lines(h);
        TrackTowards(h, east: false, "Ascom|7");
        Move(h, Axis.Axis2, 0.001, "Page");

        ElapseToTheStop(h);
        h.Elapse(5);

        var (stop, _, _) = lines.Both(output);
        (stop["Limit"], stop["By"], stop["Asked"]).ShouldBe(
            ("west hour angle passed", "Tracking during Move 0, 0.001", "Ascom|7"));
    }

    [Theory]
    [InlineData(44)]
    [InlineData(-44)]
    public void While_settling_it_says_so_and_who_asked_for_the_slew(double latitude)
    {
        using var h = German(latitude);
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(100);
        var lines = new Lines(h);
        Track(h, Up(h, 10.0 / 15));

        using (Caller.Named("Phone"))
            Should.Throw<InvalidOperationException>(() => h.Layer.SlewToCoordinates(At(h, 11.9 / 15)));
        var at = h.Position();
        h.Elapse(5);

        var (stop, rest, _) = lines.Both(output);
        stop.Names.ShouldBe(StopFields);
        (stop["Limit"], stop["Setting"], stop["By"], stop["Asked"], stop["Done"]).ShouldBe(
            ("west hour angle passed", "12", "Settling", "Phone", "stopped"));
        // Nothing has moved it since: the clock stood still from the look that found the limit.
        stop["Axes"].ShouldBe(Axes(at));
        stop["Before"].ShouldNotBeEmpty();
        // The first look after the stop finds it at rest. That is not the time between the lines: where the slew ends
        // before the command that began it has let go of its lock, the first line waits for that look as well.
        IsOfTheRest(h, rest, TimeSpan.FromSeconds(Step), "west");
    }

    // The mount is held in the sending of its stop, while the phone switches tracking on again. The phone's call has
    // cleared the alarm when it is next to say who asked; from there it can wait only for the layer to be done.
    [Fact]
    public void Tracking_switched_on_by_another_during_the_stop_is_not_what_met_the_limit()
    {
        using var h = German();
        var lines = new Lines(h);
        TrackPastTheWest(h, "Ascom|7");
        using var cleared = new ManualResetEventSlim();
        var phone = new Thread(() =>
        {
            using (Caller.Named("Phone")) h.Layer.Tracking = true;
        }) { IsBackground = true };
        h.Layer.Noted += (_, note) =>
        {
            if (note is { Method: "set_LimitAlarm", Message: "False" }) cleared.Set();
        };
        var waits = false;
        h.Link.Sending = command =>
        {
            if (command != "stop|1|False" || !phone.ThreadState.HasFlag(ThreadState.Unstarted)) return;
            phone.Start();
            waits = cleared.Wait(Limit)
                    && SpinWait.SpinUntil(() => phone.ThreadState.HasFlag(ThreadState.WaitSleepJoin), Limit);
        };

        h.ElapseUntilStoppedByALimit(10, Step);

        waits.ShouldBeTrue("the phone did not get as far as waiting for the stop");
        phone.Join(Limit).ShouldBeTrue("the phone's call did not end");
        h.Layer.Tracking.ShouldBeTrue();
        new Fields(lines.Notes[0].Message)["Asked"].ShouldBe("Ascom|7");
    }

    // The layer drops what the log throws, and so does this: it also makes the words.
    [Fact]
    public void A_line_that_cannot_be_written_does_not_keep_the_next_from_being()
    {
        using var h = German();
        var tried = new List<string>();
        var log = new LimitLog(h.Clock.Time, (method, _) =>
        {
            tried.Add(method);
            throw new IOException("The log is full");
        });
        log.Stopped(new LimitStop(LimitKind.HourAngleWest, new AxisPosition(192.5, 160), null, LimitCause.Tracking,
            0, 0, "Page", null, h.Options, h.Clock.GetTimestamp()));
        log.Moved();

        log.Flush();

        tried.ShouldBe(["LimitStop", "LimitRest"]);
    }

    [Fact]
    public void A_ReSync_does_not_change_who_switched_tracking_on()
    {
        using var h = German();
        var lines = new Lines(h);
        Track(h, Up(h, 0), "Ascom|7");
        using (Caller.Named("Page")) h.Layer.ReSyncToPark(Up(h, 12.5 / 15));

        ElapseToTheStop(h);
        h.Elapse(1);

        lines.Both(output).Stop["Asked"].ShouldBe("Ascom|7");
    }

    [Fact]
    public void Whoever_unparked_the_mount_is_who_asked_for_the_tracking_that_starts()
    {
        using var h = German(more: o => o with { AtPark = true, ParkPosition = new AxisPosition(192.5, 160) });
        var lines = new Lines(h);
        using (Caller.Named("Phone")) h.Layer.Unpark();

        ElapseToTheStop(h);
        h.Elapse(1);

        lines.Both(output).Stop["Asked"].ShouldBe("Phone");
    }

    [Fact]
    public void The_allowance_is_given_and_past_is_from_the_setting()
    {
        using var h = German(allowance: 1);
        var lines = new Lines(h);
        Track(h, Up(h, 12.9 / 15));

        ElapseToTheStop(h);
        h.Elapse(1);

        var (stop, _, _) = lines.Both(output);
        (stop["Setting"], stop["Allowance"]).ShouldBe(("12", "1"));
        stop.Number("Past").ShouldBeInRange(1, 1.1);
    }

    // The rate is of the axis named, in degrees a second; none is tracking.
    [Theory]
    [InlineData(AlignmentMode.Polar, 99.9, 20, null, "axis 1", "100")]
    [InlineData(AlignmentMode.Polar, 0, 75, 2.0, "axis 2", "80")]
    [InlineData(AlignmentMode.Polar, 0, -5, -2.0, "axis 2", "-10")]
    [InlineData(AlignmentMode.Polar, 0, 5, -2.0, "horizon", "30")]
    [InlineData(AlignmentMode.AltAz, 0, 75, 2.0, "axis 2", "80")]
    public void Other_limits_have_no_allowance(
        AlignmentMode mode, double axis1, double axis2, double? move, string limit, string setting)
    {
        using var h = Fork(limit == "horizon" ? 30 : -90, mode);
        var lines = new Lines(h);
        if (move is { } rate)
        {
            h.Layer.ReSyncToPark(new AxisPosition(axis1, axis2));
            Move(h, limit == "axis 1" ? Axis.Axis1 : Axis.Axis2, rate, "Page");
        }
        else Track(h, new AxisPosition(axis1, axis2));

        var at = ElapseToTheStop(h, 0.25)[^1].At;
        h.Elapse(5);

        double Past(AxisPosition there) => limit switch
        {
            "axis 1" => there.Axis1Degrees - 100,
            "axis 2" => move > 0 ? there.Axis2Degrees - 80 : -10 - there.Axis2Degrees,
            _ => 30 - h.Geometry.ToHorizontal(h.Geometry.MountToApp(there)).AltitudeDegrees
        };
        var (stop, rest, _) = lines.Both(output);
        stop.Names.ShouldBe(StopFields);
        (stop["Limit"], stop["Setting"], stop["Allowance"]).ShouldBe(($"{limit} passed", setting, "none"));
        stop["Past"].ShouldBe(Four(Past(at)));
        stop.Number("Past").ShouldBeGreaterThan(0);
        if (mode == AlignmentMode.AltAz) stop["Side"].ShouldBe("pierUnknown");
        else stop["Side"].ShouldNotBe("pierUnknown");
        (rest["Limit"], rest["Axes"], rest["Past"]).ShouldBe(
            ($"{limit}, at rest", Axes(h.Position()), Four(Past(h.Position()))));
    }

    [Fact]
    public void Nobody_named_is_the_server()
    {
        using var h = German();
        var lines = new Lines(h);
        Stand(h, Up(h, 12.5 / 15));

        ElapseToTheStop(h);
        h.Elapse(1);

        lines.Both(output).Stop["Asked"].ShouldBe("Server");
    }

    [Fact]
    public void With_no_look_before_it_the_field_is_empty()
    {
        using var h = German();
        var lines = new Lines(h);
        h.Layer.ReSyncToPark(Up(h, 11.9 / 15));
        Move(h, Axis.Axis1, 2, "Page");
        h.Clock.Advance(1);

        h.Layer.Update();
        h.Elapse(2);

        lines.Both(output).Stop["Before"].ShouldBeEmpty();
    }

    // As the server runs it: from polls, each with the time it was sent.
    [Fact]
    public void From_polls_the_look_before_has_the_time_its_poll_was_sent_and_rest_the_place_of_a_later_poll()
    {
        using var h = German();
        var lines = new Lines(h);
        TrackPastTheWest(h);
        // The reply is a tenth of a second on its way.
        (AxisPosition At, DateTime Utc) Poll()
        {
            h.Clock.Advance(0.4);
            var sent = h.Clock.GetTimestamp();
            var seen = (h.Position(), h.Clock.Time.GetUtcNow().UtcDateTime);
            h.Clock.Advance(0.1);
            h.Layer.Update(seen.Item1, sent);
            return seen;
        }

        var first = Poll();
        lines.Notes.ShouldBeEmpty("one reading past a limit stops nothing");
        Poll();
        lines.Notes.Length.ShouldBe(1);
        // This one finds both axes at rest, and was sent before that was known.
        Poll();
        lines.Notes.Length.ShouldBe(1);
        var place = Poll();

        var (stop, rest, _) = lines.Both(output);
        stop["Before"].ShouldBe(Before(first));
        (rest["Axes"], rest["Took"]).ShouldBe((Axes(place.At), "0.500 s"));
    }

    // By order, and not by time: what the mount had been sent as each line was written, and then what was announced.
    [Theory]
    [InlineData("tracking")]
    [InlineData("tracking, polled")]
    [InlineData("a move")]
    [InlineData("settling")]
    public void The_stop_is_sent_before_the_line_is_written_and_the_notice_comes_after_it(string road)
    {
        using var h = German();
        var events = new ConcurrentQueue<string>();
        h.Link.Sending = command =>
        {
            if (command.StartsWith("stop|", StringComparison.Ordinal)) events.Enqueue(command);
        };
        h.Layer.Noted += (_, note) =>
        {
            if (note.Message.StartsWith("Limit:", StringComparison.Ordinal)) events.Enqueue(note.Method);
        };
        h.Layer.Faulted += (_, message) => events.Enqueue(message);

        switch (road)
        {
            case "settling":
                SettlePastTheWest(h);
                break;
            case "tracking, polled":
                TrackPastTheWest(h);
                for (var poll = 0; poll < 2; poll++)
                {
                    h.Clock.Advance(Step);
                    h.Layer.Update(h.Position(), h.Clock.GetTimestamp());
                }
                break;
            case "a move":
                h.Layer.ReSyncToPark(Up(h, 11.9 / 15));
                Move(h, Axis.Axis1, 2, "Page");
                h.ElapseUntilStoppedByALimit(10, Step);
                break;
            default:
                TrackPastTheWest(h);
                h.ElapseUntilStoppedByALimit(10, Step);
                break;
        }

        // The last four: standing the mount and slewing it send stops of their own.
        events.TakeLast(4).ShouldBe(
        [
            "stop|1|False", "stop|2|False", "LimitStop", "The west hour angle limit was passed; the mount was stopped"
        ]);
        events.Count(e => e == "LimitStop").ShouldBe(1);
    }

    // A slew that meets the limit in its settle time. It is held at the first wait of that until the command that began
    // it has returned: one that ends sooner ends inside the command, which has a lock, and leaves its line for later.
    private static void SettlePastTheWest(LayerHarness h)
    {
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(100);
        Track(h, Up(h, 10.0 / 15));
        var held = false;
        h.OnPause = delay =>
        {
            if (held || delay != h.Options.AltAzInterval) return;
            h.Run.Reset();
            Volatile.Write(ref held, true);
        };
        var slew = h.Layer.SlewToCoordinatesAsync(At(h, 11.9 / 15));
        SpinWait.SpinUntil(() => Volatile.Read(ref held), Limit).ShouldBeTrue("the slew did not come to settle");
        h.Run.Set();
        SpinWait.SpinUntil(() => slew.IsCompleted, Limit).ShouldBeTrue("the slew did not end");
    }

    // The limit is found by an update made inside a command, where nothing may be written: a new park position is
    // announced with the command's lock held.
    private static void MeetTheLimitInsideACommand(LayerHarness h)
    {
        TrackPastTheWest(h);
        h.Elapse(Step);
        h.Layer.ParkPositionChanged += (_, _) => h.Layer.Update();
        h.Clock.Advance(Step);
        h.Layer.SetPark();
        h.Faults.ShouldHaveSingleItem();
    }

    [Fact]
    public void A_line_left_waiting_is_written_by_the_next_poll()
    {
        using var h = German();
        var lines = new Lines(h);

        MeetTheLimitInsideACommand(h);

        lines.Notes.ShouldBeEmpty("a line was written with a lock held");
        h.Elapse(Step);
        lines.Both(output).Stop["Asked"].ShouldBe("Page");
    }

    [Fact]
    public void A_line_left_waiting_is_written_when_the_layer_is_closed_and_nothing_after_it()
    {
        using var h = German();
        var lines = new Lines(h);
        MeetTheLimitInsideACommand(h);
        lines.Notes.ShouldBeEmpty();

        h.Layer.Dispose();

        lines.Notes.Select(n => n.Method).ShouldBe(["LimitStop"]);
        // The mount rests now, which a layer still open would say.
        h.Elapse(2);
        h.Layer.Dispose();
        lines.Notes.Select(n => n.Method).ShouldBe(["LimitStop"]);
    }

    [Fact]
    public void A_log_that_fails_does_not_make_closing_the_layer_fail()
    {
        using var h = German();
        var tried = 0;
        MeetTheLimitInsideACommand(h);
        h.Layer.Noted += (_, note) =>
        {
            if (note.Method != "LimitStop") return;
            tried++;
            throw new IOException("The log is full");
        };

        Should.NotThrow(h.Layer.Dispose);

        tried.ShouldBe(1);
    }

    // Tracking switched on again makes the second line, which then waits behind the first as the layer is closed.
    [Fact]
    public void Closing_the_layer_does_not_wait_for_a_line_another_thread_is_writing()
    {
        using var h = German();
        var lines = new Lines(h);
        TrackPastTheWest(h);
        bool? closed = null;
        h.Layer.Noted += (_, note) =>
        {
            if (note.Method != "LimitStop") return;
            closed = Task.Run(() =>
            {
                h.Layer.Tracking = true;
                h.Layer.Dispose();
            }).Wait(Limit);
        };

        h.ElapseUntilStoppedByALimit(10, Step);

        closed.ShouldBe(true);
        lines.Both(output).AtRest["Limit"].ShouldBe("west hour angle, commanded again before it was at rest");
    }

    [Fact]
    public void A_log_that_fails_leaves_the_mount_stopped_and_the_notice_made()
    {
        using var h = German();
        TrackPastTheWest(h);
        var failed = 0;
        h.Layer.Noted += (_, note) =>
        {
            if (!note.Message.StartsWith("Limit:", StringComparison.Ordinal)) return;
            failed++;
            throw new IOException("The log is full");
        };
        var sent = h.Link.Sent.Count;

        h.Elapse(3);

        failed.ShouldBe(2, "both lines were tried");
        h.Layer.Tracking.ShouldBeFalse();
        h.Link.Sent.Skip(sent).Where(c => c.StartsWith("stop|", StringComparison.Ordinal))
            .ShouldBe(["stop|1|False", "stop|2|False"]);
        h.Faults.ShouldBe(["The west hour angle limit was passed; the mount was stopped"]);
    }

    [Fact]
    public void A_stop_given_while_the_line_is_written_is_not_held_up()
    {
        using var h = German();
        TrackPastTheWest(h);
        bool? cameBack = null;
        h.Layer.Noted += (_, note) =>
        {
            if (note.Method == "LimitStop")
                cameBack = Task.Run(() => h.Layer.StopAxis(Axis.Axis1, false)).Wait(Limit);
        };

        h.ElapseUntilStoppedByALimit(10, Step);

        cameBack.ShouldBe(true);
    }

    // The second line is queued while the first is being written, by a thread that finds the writing taken.
    [Fact]
    public void A_line_made_while_another_is_written_is_written_after_it()
    {
        using var h = German();
        TrackPastTheWest(h);
        var ended = new List<string>();
        h.Layer.Noted += (_, note) =>
        {
            if (!note.Message.StartsWith("Limit:", StringComparison.Ordinal)) return;
            if (note.Method == "LimitStop")
            {
                h.Clock.Advance(1);
                Task.Run(h.Layer.Update).Wait(Limit).ShouldBeTrue("the update was held up by the log");
            }
            ended.Add(note.Method);
        };

        h.ElapseUntilStoppedByALimit(10, Step);

        ended.ShouldBe(["LimitStop", "LimitRest"]);
    }

    [Fact]
    public void A_limit_that_parks_has_its_at_rest_line_from_before_the_park()
    {
        using var h = German(more: o => o with { MeridianAction = LimitAction.Park, MeridianPark = Safe });
        var lines = new Lines(h);
        TrackPastTheWest(h);

        h.ElapseUntilStoppedByALimit(10, Step);
        // The park runs on a thread of its own and moves this same clock: no time is let pass here till it is over.
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == 1, Limit).ShouldBeTrue("the park was not made");
        SpinWait.SpinUntil(() => h.Layer.AtPark, Limit).ShouldBeTrue("the mount did not park");
        h.Elapse(1);

        var (stop, rest, _) = lines.Both(output);
        stop["Done"].ShouldBe("stopped, then to park at Safe");
        rest["Limit"].ShouldBe("west hour angle, at rest");
        rest.Number("Axes").ShouldBe(192, 1);
        h.Position().Axis1Degrees.ShouldBe(90, 0.01);
    }

    // The log alone asks where the mount stands between the park's stop and its move. That it is not told must not
    // keep the mount from parking.
    [Fact]
    public void A_place_that_cannot_be_read_leaves_the_park_as_it_was()
    {
        using var h = German(more: o => o with { MeridianAction = LimitAction.Park, MeridianPark = Safe });
        var lines = new Lines(h);
        TrackPastTheWest(h);
        // Two stops are the limit's, and two the park's. The harness answers one command at a time.
        var stops = 0;
        var refused = 0;
        h.Link.AlterReply = (command, reply) =>
        {
            if (command.StartsWith("stop|", StringComparison.Ordinal)) stops++;
            if (stops < 4 || refused > 0 || command != "degrees|1") return reply;
            refused++;
            return "!0";
        };

        h.ElapseUntilStoppedByALimit(10, Step);
        SpinWait.SpinUntil(() => h.Layer.LimitParksSettled == 1, Limit).ShouldBeTrue("the park was not made");
        SpinWait.SpinUntil(() => h.Layer.AtPark, Limit).ShouldBeTrue("the mount did not park");
        h.Elapse(1);

        refused.ShouldBe(1);
        var rest = lines.Both(output).AtRest;
        (rest["Limit"], rest["Axes"], rest["Past"]).ShouldBe(("west hour angle, at rest", "", ""));
        h.Faults.Count.ShouldBe(1);
    }

    // An abort waits for the axes to rest as the limit is found. The layer makes no park then, so none is told of.
    [Fact]
    public async Task A_limit_met_during_a_stop_parks_nothing_and_says_only_that_it_stopped()
    {
        using var h = German(more: o => o with { MeridianAction = LimitAction.Park, MeridianPark = Safe });
        var lines = new Lines(h);
        TrackPastTheWest(h);
        h.Elapse(Step);
        h.Faults.ShouldBeEmpty("one reading past a limit stops nothing");
        var moving = true;
        h.Link.AlterReply = (command, reply) =>
            Volatile.Read(ref moving) && command.StartsWith("axisstatus|", StringComparison.Ordinal)
                ? "=False|False|True"
                : reply;
        using var waiting = new ManualResetEventSlim();
        h.Run.Reset();
        h.OnPause = _ => waiting.Set();
        var abort = Task.Run(h.Layer.AbortSlew);
        waiting.Wait(Limit).ShouldBeTrue("the abort did not wait for the axes");

        h.Layer.Update();
        Volatile.Write(ref moving, false);
        h.Run.Set();
        await abort.WaitAsync(Limit);
        h.Elapse(1);

        h.Layer.LimitParksAsked.ShouldBe(0);
        lines.Both(output).Stop["Done"].ShouldBe("stopped");
    }

    [Fact]
    public void Moved_again_before_it_is_at_rest_it_says_so()
    {
        using var h = new LayerHarness(simulator: new SimulatorSettings { Acceleration = 0.5 });
        var lines = new Lines(h);
        Move(h, Axis.Axis1, 2, "Page");
        ElapseToTheStop(h, 0.25);
        h.Clock.Advance(0.25);

        Move(h, Axis.Axis1, -2, "Page");
        h.Elapse(1);

        var rest = lines.Both(output).AtRest;
        rest.Names.ShouldBe(["Limit", "After"]);
        (rest["Limit"], rest["After"]).ShouldBe(
            ("west hour angle, commanded again before it was at rest", "0.250 s"));
        // Then it does come to rest, which is nothing to do with the limit.
        h.Layer.StopAxis(Axis.Axis1, false);
        h.Elapse(20);
        h.Layer.Slewing.ShouldBeFalse();
        lines.Rests.ShouldBe(1);
    }

    [Fact]
    public void Axes_slow_to_stop_have_one_line_when_they_do()
    {
        using var h = German();
        var lines = new Lines(h);
        TrackPastTheWest(h);
        h.ElapseUntilStoppedByALimit(10, Step);
        var moving = true;
        h.Link.AlterReply = (command, reply) =>
            moving && command.StartsWith("axisstatus|", StringComparison.Ordinal) ? "=False|False|True" : reply;

        h.Elapse(12);
        lines.Rests.ShouldBe(0);
        h.Faults[^1].ShouldBe("The axes did not stop");
        moving = false;
        h.Elapse(5);

        lines.Both(output).AtRest.Number("Took").ShouldBeGreaterThanOrEqualTo(12);
    }

    // Set to stand elsewhere once at rest, before a poll has said where: the place it had is not known.
    [Fact]
    public void With_the_place_not_known_the_fields_are_empty()
    {
        using var h = German();
        var lines = new Lines(h);
        TrackPastTheWest(h);
        h.ElapseUntilStoppedByALimit(10, Step);
        h.Clock.Advance(Step);
        h.Layer.UpdateWithoutPosition();
        lines.Rests.ShouldBe(0);

        h.Layer.ReSyncToPark(new AxisPosition(90, 60));
        h.Elapse(1);

        var rest = lines.Both(output).AtRest;
        (rest["Limit"], rest["Axes"], rest["Past"], rest["Took"]).ShouldBe(
            ("west hour angle, at rest", "", "", "0.500 s"));
    }

    [Fact]
    public void Numbers_are_written_the_same_whatever_the_region()
    {
        var region = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            using var h = German(allowance: 0.5);
            var lines = new Lines(h);
            Track(h, Up(h, 12.6 / 15));

            var looks = ElapseToTheStop(h);
            h.Elapse(1);

            var (stop, rest, _) = lines.Both(output);
            IsOfTheStop(h, stop, looks);
            (stop["Allowance"], rest["Took"]).ShouldBe(("0.5", "0.500 s"));
        }
        finally
        {
            CultureInfo.CurrentCulture = region;
        }
    }
}
