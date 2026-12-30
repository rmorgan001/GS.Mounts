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
using System.Runtime.CompilerServices;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.Simulator;
using Shouldly;
using Xunit.Abstractions;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>What the log says of the side of the pier: which was chosen, why, and who asked.</summary>
public sealed class GotoSideLogTests(ITestOutputHelper output)
{
    private const string Decision = "GotoSideDecision";
    private const string Mismatch = "GotoSideMismatch";
    private const string Request = "SideOfPierRequest";
    private const string Result = "SideOfPierResult";
    private const string Changed = "SideOfPierChanged";
    private const string Headroom = "MeridianHeadroom";

    private static readonly (string Label, int Values)[] DecisionFields =
    [
        ("Id", 1), ("Caller", 0), ("Asked", 1), ("Kind", 1), ("RA", 1), ("Dec", 1), ("HA", 1), ("Mount", 2), ("App", 2),
        ("Side", 1), ("Normal", 3), ("Other", 3), ("MoveNormal", 1), ("MoveOther", 1), ("Sky", 1), ("Small", 1),
        ("Pole", 1), ("AheadNormal", 1), ("AheadOther", 1), ("Guard", 1), ("Chosen", 1), ("Reason", 1), ("Flags", 1)
    ];

    private static readonly (string Label, int Values)[] MismatchFields =
        [("Id", 1), ("Asked", 1), ("Said", 1), ("SaidWhy", 1), ("Ended", 1), ("EndedWhy", 1)];

    private static readonly (string Label, int Values)[] RequestFields =
    [
        ("Id", 1), ("Caller", 0), ("Asked", 1), ("Side", 1), ("HA", 1), ("InFlipLimits", 1), ("InAllowance", 1),
        ("Result", 1), ("Why", 1)
    ];

    private static readonly (string Label, int Values)[] ResultFields =
        [("Id", 1), ("From", 1), ("To", 1), ("Seconds", 1), ("Ended", 1)];

    private static readonly (string Label, int Values)[] SyncFields =
        [("Before", 1), ("Kept", 1), ("Axis1", 1), ("Axis2", 1)];

    private static readonly (string Label, int Values)[] ChangedFields =
        [("From", 1), ("To", 1), ("Axis2", 1), ("Slewing", 1), ("Slew", 1)];

    private static readonly (string Label, int Values)[] HeadroomFields = [("Minutes", 1), ("Stage", 1), ("Action", 1)];

    // The notes of a mount, each kind of line read back by its labels. A motion writes from a thread of its own.
    private sealed class Log
    {
        private readonly ConcurrentQueue<LayerNote> _notes = new();

        public Log(LayerHarness h) => h.Layer.Noted += (_, note) => _notes.Enqueue(note);

        public LayerNote[] Notes(string method) => [.. _notes.Where(note => note.Method == method)];

        public Dictionary<string, string>[] Decisions(string? kind = null) =>
            [.. Notes(Decision).Select(note => Read(note.Message, DecisionFields))
                .Where(line => kind is null || line["Kind"] == kind)];

        public Dictionary<string, string>[] Mismatches() =>
            Lines(Mismatch, MismatchFields);

        public Dictionary<string, string>[] Lines(string method, (string Label, int Values)[] fields) =>
            [.. Notes(method).Select(note => Read(note.Message, fields))];
    }

    // Every label must be there, in its order and with its number of values. A caller may be of one or two.
    private static Dictionary<string, string> Read(string message, (string Label, int Values)[] fields)
    {
        var parts = message.Split('|');
        var line = new Dictionary<string, string>();
        var at = 0;
        for (var i = 0; i < fields.Length; i++)
        {
            parts[at].ShouldBe(fields[i].Label, message);
            var end = i + 1 < fields.Length ? Array.IndexOf(parts, fields[i + 1].Label, at + 2) : parts.Length;
            var values = parts[(at + 1)..end];
            if (fields[i].Values > 0) values.Length.ShouldBe(fields[i].Values, $"{fields[i].Label} in {message}");
            line[fields[i].Label] = string.Join('|', values);
            at = end;
        }
        return line;
    }

    private static double Number(string text)
    {
        text.ShouldMatch(@"^-?\d+\.\d{4}$");
        return double.Parse(text, CultureInfo.InvariantCulture);
    }

    private static string Name(PierSide side) => "pier" + side;

    // Counterweight up three degrees past the meridian; the target of its GoTo is five degrees past.
    private static (LayerHarness Harness, EquatorialCoordinates Target, Log Log) UpWestOfTheMeridian(
        GotoSide option = GotoSide.KeepCurrent, double latitude = 44, double margin = 10, double trackingLimit = 10,
        Func<PointingOptions, PointingOptions>? more = null)
    {
        var h = Harness(option, latitude, margin, trackingLimit, more);
        Stand(h, Up(h, 3.0 / 15));
        return (h, At(h, 5.0 / 15), new Log(h));
    }

    private static void Choose(LayerHarness h, GotoSide option)
    {
        var now = h.Layer.Options;
        h.Layer.Reconfigure(now with { Geometry = now.Geometry with { GotoSideNearMeridian = option } });
        h.Layer.Options.Geometry.GotoSideNearMeridian.ShouldBe(option);
    }

    // ---- One line for each GoTo --------------------------------------------------------------------------

    [Fact]
    public void One_GoTo_writes_one_decision_line()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target, log) = UpWestOfTheMeridian(latitude: latitude);
            using var _ = h;
            var from = h.Layer.SideOfPier;

            h.Layer.SlewToCoordinates(target);

            var line = log.Decisions().ShouldHaveSingleItem();
            output.WriteLine(log.Notes(Decision)[0].Message);
            log.Notes(Decision)[0].Level.ShouldBe(NoteLevel.Information);
            line["Kind"].ShouldBe("GoTo");
            line["Caller"].ShouldBe("Server");
            line["Asked"].ShouldBeEmpty();
            line["Side"].ShouldBe(Name(from));
            line["Chosen"].ShouldBe(Name(h.Layer.SideOfPier));
            line["Reason"].ShouldBe("KeepCurrent");
            line["Guard"].ShouldBe("On");
            line["Flags"].ShouldBeEmpty();
            log.Mismatches().ShouldBeEmpty();
        }
    }

    public static TheoryData<SideReason> EveryReason => [.. Enum.GetValues<SideReason>()];

    [Theory, MemberData(nameof(EveryReason))]
    public void Every_reason_has_its_line(SideReason reason)
    {
        foreach (var latitude in Latitudes)
        {
            var option = reason switch
            {
                SideReason.Normal => GotoSide.Normal,
                SideReason.SmallMove => GotoSide.NormalKeepSmall,
                SideReason.Shortest => GotoSide.Shortest,
                _ => GotoSide.KeepCurrent
            };
            using var h = Harness(option, latitude, trackingLimit: reason == SideReason.Guard ? 0 : 10);
            var log = new Log(h);
            Stand(h, reason switch
            {
                SideReason.AtPole => h.Options.HomePosition,
                SideReason.ForcedFlip => Normal(h, -0.5),
                _ => Up(h, 3.0 / 15)
            });

            if (reason == SideReason.ForcedFlip)
            {
                h.Layer.SideOfPier = Other(h.Layer.SideOfPier);
                h.WaitWhileSlewing();
            }
            else
            {
                h.Layer.SlewToCoordinates(reason switch
                {
                    SideReason.OutsideLimits => At(h, -3),
                    SideReason.TargetAtPole => At(h, 0.1, 90),
                    SideReason.AtPole => At(h, -5.0 / 60),
                    SideReason.Guard => At(h, 14.0 / 15),
                    _ => At(h, 5.0 / 15)
                });
            }

            var line = log.Decisions().ShouldHaveSingleItem();
            line["Reason"].ShouldBe($"{reason}");
            line["Kind"].ShouldBe(reason == SideReason.ForcedFlip ? "Flip" : "GoTo");
            line["Pole"].ShouldBe($"{reason == SideReason.AtPole}");
            line["Guard"].ShouldBe(reason switch
            {
                SideReason.Guard => "Used",
                SideReason.ForcedFlip => "Off",
                _ => "On"
            });
            // At the pole itself the mount has no side to read afterwards.
            if (reason != SideReason.TargetAtPole) line["Chosen"].ShouldBe(Name(h.Layer.SideOfPier));
            var alone = reason is SideReason.OutsideLimits or SideReason.TargetAtPole;
            (line["Other"] == "||").ShouldBe(alone);
            (line["MoveOther"] == "").ShouldBe(alone);
            (line["AheadOther"] == "").ShouldBe(alone);
        }
    }

    // The clock is moved between the GoTo being accepted and the slew working out where to go, over the moment at
    // which the side kept comes within the margin of the limit.
    [Fact]
    public void The_line_says_the_side_the_mount_was_sent_to_and_not_the_one_the_check_found()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude, trackingLimit: 0);
            Stand(h, Up(h, 11.0 / 15));
            var up = h.Layer.SideOfPier;
            // Ten minutes of tracking are 2.507 degrees, and the limit is at 15.
            var target = At(h, 12.4 / 15);
            var log = new Log(h);
            h.Layer.Noted += (_, note) =>
            {
                if (note.Method == "SlewMount") h.Clock.Advance(60);
            };
            h.Layer.DestinationSideOfPier(target).ShouldBe(up);

            h.Layer.SlewToCoordinates(target);

            Letter(h).ShouldBe('N', "the clock was not moved in time to change the choice");
            var line = log.Decisions("GoTo").ShouldHaveSingleItem();
            line["Chosen"].ShouldBe(Name(h.Layer.SideOfPier));
            line["Reason"].ShouldBe("Guard");
            line["Guard"].ShouldBe("Used");
            Number(line["HA"]).ShouldBeGreaterThan(12.6 / 15);
        }
    }

    // As above, but the target has gone below the horizon limit by then: nothing is chosen to say.
    [Fact]
    public void A_GoTo_that_fails_before_it_moves_still_has_its_line()
    {
        using var h = Harness(GotoSide.KeepCurrent, 44, more: o => o with
        {
            HorizonLimitsSlews = true, MinimumAltitudeDegrees = 30
        });
        Stand(h, Normal(h, 3));
        var hourAngle = 0.0;
        while (CoordinateTransforms.ToHorizontal(hourAngle + 0.01, 20, 44).AltitudeDegrees > 30) hourAngle += 0.01;
        var log = new Log(h);
        h.Layer.Noted += (_, note) =>
        {
            if (note.Method == "SlewMount") h.Clock.Advance(120);
        };

        Should.Throw<SlewException>(() => h.Layer.SlewToCoordinates(At(h, hourAngle)));

        log.Decisions().ShouldHaveSingleItem()["Reason"].ShouldBe("OutsideLimits");
    }

    [Fact]
    public void A_GoTo_that_is_refused_has_no_line()
    {
        var (h, target, log) = UpWestOfTheMeridian(
            more: o => o with { MinimumAltitudeDegrees = 89, HorizonLimitsSlews = true });
        using var _ = h;

        Should.Throw<SlewException>(() => h.Layer.SlewToCoordinates(target));

        log.Decisions().ShouldBeEmpty();
    }

    [Fact]
    public void The_numbers_are_written_with_a_point_on_a_French_computer()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        try
        {
            $"{0.5}".ShouldBe("0,5");
            var (h, target, log) = UpWestOfTheMeridian(GotoSide.NormalKeepSmall);
            using var _ = h;
            var from = h.Position();
            var app = h.Geometry.MountToApp(from);
            var other = Up(h, 5.0 / 15);
            var normal = Normal(h, 5.0 / 15);

            h.Layer.DestinationSideOfPier(target);
            h.Layer.SlewToCoordinates(target);

            log.Decisions().Length.ShouldBe(2);
            foreach (var line in log.Decisions())
            {
                Number(line["RA"]).ShouldBe(target.RightAscensionHours, 0.0001);
                Number(line["Dec"]).ShouldBe(20, 0.0001);
                Number(line["HA"]).ShouldBe(5.0 / 15, 0.001);
                Place(line["Mount"], from);
                Place(line["App"], app);
                Place(line["Normal"], normal, Name(h.Geometry.SideOfPier(h.Geometry.MountToApp(normal))));
                Place(line["Other"], other, Name(h.Geometry.SideOfPier(h.Geometry.MountToApp(other))));
                Number(line["MoveNormal"]).ShouldBe(Math.Abs(normal.Axis1Degrees - from.Axis1Degrees), 0.01);
                Number(line["MoveOther"]).ShouldBe(2, 0.01);
                Number(line["Sky"]).ShouldBe(2 * Math.Cos(20 * Math.PI / 180), 0.01);
                line["Small"].ShouldBe("True");
                line["Pole"].ShouldBe("False");
                // At 15.041 seconds of arc a second. The limit is at 15 degrees, and 10 more are allowed.
                Number(line["AheadNormal"]).ShouldBe(200 / 15.041 * 60, 0.2);
                Number(line["AheadOther"]).ShouldBe(20 / 15.041 * 60, 0.2);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }

        static void Place(string text, AxisPosition at, string? side = null)
        {
            var parts = text.Split('|');
            Number(parts[0]).ShouldBe(at.Axis1Degrees, 0.01);
            Number(parts[1]).ShouldBe(at.Axis2Degrees, 0.01);
            if (side is not null) parts[2].ShouldBe(side);
        }
    }

    // ---- Questions ---------------------------------------------------------------------------------------

    [Fact]
    public void A_question_has_an_id_of_its_own_and_the_GoTo_that_follows_names_it()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;

        var said = h.Layer.DestinationSideOfPier(target);
        h.Elapse(50);
        // 50 seconds of arc away: within one minute of it.
        h.Layer.SlewToCoordinates(target with { DeclinationDegrees = target.DeclinationDegrees + 50 / 3600.0 });
        h.Layer.SlewToCoordinates(At(h, -3));

        var lines = log.Decisions();
        lines.Length.ShouldBe(3);
        lines[0]["Kind"].ShouldBe("Question");
        lines[0]["Asked"].ShouldBeEmpty();
        lines[0]["Chosen"].ShouldBe(Name(said));
        lines[1]["Kind"].ShouldBe("GoTo");
        lines[1]["Asked"].ShouldBe(lines[0]["Id"]);
        lines[2]["Asked"].ShouldBeEmpty();
        lines.Select(line => line["Id"]).Distinct().Count().ShouldBe(3);
        log.Mismatches().ShouldBeEmpty();
    }

    [Fact]
    public void A_GoTo_to_other_coordinates_or_a_minute_later_names_no_question()
    {
        foreach (var late in new[] { false, true })
        {
            var (h, target, log) = UpWestOfTheMeridian();
            using var _ = h;
            h.Layer.DestinationSideOfPier(target);

            if (late) h.Elapse(61);
            // Two minutes of arc away, if not late.
            h.Layer.SlewToCoordinates(late
                ? target
                : target with { DeclinationDegrees = target.DeclinationDegrees + 2 / 60.0 });

            log.Decisions("GoTo").ShouldHaveSingleItem()["Asked"].ShouldBeEmpty();
        }
    }

    [Fact]
    public void The_same_question_with_the_same_answer_is_written_once_a_minute_at_most()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;

        for (var second = 0; second < 60; second++)
        {
            if (second > 0) h.Elapse(1);
            h.Layer.DestinationSideOfPier(target);
        }
        var first = log.Decisions().ShouldHaveSingleItem();

        // Another answer is written at once, and then held back in its turn.
        Choose(h, GotoSide.Normal);
        h.Layer.DestinationSideOfPier(target);
        h.Layer.DestinationSideOfPier(target);
        log.Decisions().Length.ShouldBe(2);
        log.Decisions()[1]["Chosen"].ShouldNotBe(first["Chosen"]);
        log.Decisions()[1]["Id"].ShouldNotBe(first["Id"]);

        // The same side for another reason is another answer. The move is a small one.
        Choose(h, GotoSide.KeepCurrent);
        h.Layer.DestinationSideOfPier(target);
        Choose(h, GotoSide.NormalKeepSmall);
        h.Layer.DestinationSideOfPier(target);
        log.Decisions().Select(line => line["Reason"])
            .ShouldBe(["KeepCurrent", "Normal", "KeepCurrent", "SmallMove"]);

        h.Elapse(60);
        h.Layer.DestinationSideOfPier(target);
        log.Decisions().Length.ShouldBe(5);
    }

    [Fact]
    public void A_question_held_back_is_still_the_one_the_GoTo_names()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;
        h.Layer.DestinationSideOfPier(target);
        h.Elapse(50);
        h.Layer.DestinationSideOfPier(target);
        h.Elapse(50);

        h.Layer.SlewToCoordinates(target);

        log.Decisions().Length.ShouldBe(2);
        log.Decisions()[1]["Asked"].ShouldBe(log.Decisions()[0]["Id"]);
    }

    [Fact]
    public void Several_clients_asking_of_several_targets_in_turn_are_each_written_once()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;

        for (var second = 0; second < 50; second++)
        {
            for (var client = 1; client <= 3; client++)
            for (var other = 0; other < 5; other++)
            {
                using (Caller.Named($"Ascom|{client}"))
                    h.Layer.DestinationSideOfPier(target with { DeclinationDegrees = 20 + other });
            }
            h.Elapse(1);
        }

        log.Decisions().Length.ShouldBe(15);
        log.Decisions().Select(line => line["Caller"]).Distinct().ShouldBe(["Ascom|1", "Ascom|2", "Ascom|3"]);
    }

    // What is remembered has a limit: past it the question longest not asked is forgotten, and is new when asked again.
    [Fact]
    public void Only_the_latest_questions_are_remembered()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;
        void Ask(int which) =>
            h.Layer.DestinationSideOfPier(target with { DeclinationDegrees = which * 0.5 });
        for (var i = 0; i < GotoSideLog.Remembered; i++)
        {
            Ask(i);
            h.Clock.Advance(0.001);
        }
        Ask(0);
        log.Decisions().Length.ShouldBe(GotoSideLog.Remembered);
        h.Clock.Advance(0.001);

        Ask(GotoSideLog.Remembered);

        log.Decisions().Length.ShouldBe(GotoSideLog.Remembered + 1);
        Ask(0);
        Ask(2);
        log.Decisions().Length.ShouldBe(GotoSideLog.Remembered + 1, "both were asked later than the one forgotten");
        Ask(1);
        log.Decisions().Length.ShouldBe(GotoSideLog.Remembered + 2);
    }

    // The clock stands still, so however the threads fall there is one line for each target. All ask of one at once,
    // and more targets are asked of than are remembered.
    [Fact]
    public void Asked_on_several_threads_at_once_it_is_written_once()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;
        const int threads = 4, targets = 200;
        using var together = new Barrier(threads);
        var asking = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
        {
            for (var i = 0; i < targets; i++)
            {
                var asked = target with { DeclinationDegrees = i * 0.2 };
                together.SignalAndWait(TimeSpan.FromSeconds(30));
                h.Layer.DestinationSideOfPier(asked);
            }
        })).ToArray();

        foreach (var thread in asking) thread.Start();
        foreach (var thread in asking) thread.Join();

        log.Decisions().Length.ShouldBe(targets);
        log.Decisions().Select(line => line["Id"]).Distinct().Count().ShouldBe(targets);
    }

    // ---- Not as was said ---------------------------------------------------------------------------------

    [Fact]
    public void A_GoTo_that_ends_on_another_side_than_was_said_writes_a_warning()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, target, log) = UpWestOfTheMeridian(latitude: latitude);
            using var _ = h;
            var said = h.Layer.DestinationSideOfPier(target);
            Choose(h, GotoSide.Normal);

            h.Layer.SlewToCoordinates(target);

            h.Layer.SideOfPier.ShouldBe(Other(said));
            var line = log.Mismatches().ShouldHaveSingleItem();
            output.WriteLine(log.Notes(Mismatch)[0].Message);
            log.Notes(Mismatch)[0].Level.ShouldBe(NoteLevel.Warning);
            line["Id"].ShouldBe(log.Decisions("GoTo").ShouldHaveSingleItem()["Id"]);
            line["Asked"].ShouldBe(log.Decisions("Question").ShouldHaveSingleItem()["Id"]);
            line["Said"].ShouldBe(Name(said));
            line["SaidWhy"].ShouldBe("KeepCurrent");
            line["Ended"].ShouldBe(Name(h.Layer.SideOfPier));
            line["EndedWhy"].ShouldBe("Normal");
        }
    }

    [Fact]
    public async Task A_GoTo_that_was_stopped_on_its_way_ended_nowhere_and_writes_no_warning()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;
        var said = h.Layer.DestinationSideOfPier(target);
        Choose(h, GotoSide.Normal);
        using var over = new ManualResetEventSlim();
        // Held once it is over on the other side, where a slew that had ended would be given the warning.
        h.OnPause = _ =>
        {
            if (over.IsSet || h.Layer.SideOfPier == said) return;
            h.Run.Reset();
            over.Set();
        };
        var slew = h.Layer.SlewToCoordinatesAsync(target);
        over.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the slew never came to the other side");

        await h.Interrupt(slew, h.Layer.AbortSlew);

        slew.IsCanceled.ShouldBeTrue();
        h.Layer.SideOfPier.ShouldBe(Other(said));
        log.Decisions("GoTo").ShouldHaveSingleItem();
        log.Mismatches().ShouldBeEmpty();
    }

    // The stop comes as a wait of the settling ends: the slew then runs to its end, and is no less stopped.
    [Fact]
    public async Task A_GoTo_stopped_while_it_settles_writes_no_warning()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;
        var said = h.Layer.DestinationSideOfPier(target);
        Choose(h, GotoSide.Normal);
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(30);
        using var stopping = new ManualResetEventSlim();
        Task? stop = null;
        h.AfterPause = delay =>
        {
            if (stop is not null || delay != h.Options.AltAzInterval) return;
            // While the slew waits here, only the stop can tell an axis to stop, and by then it has cancelled the slew.
            h.Link.Sending = command =>
            {
                if (command.StartsWith("stop", StringComparison.Ordinal)) stopping.Set();
            };
            stop = Task.Run(h.Layer.AbortSlew);
            stopping.Wait(TimeSpan.FromSeconds(30));
        };

        var slew = h.Layer.SlewToCoordinatesAsync(target);
        await slew.WaitAsync(TimeSpan.FromSeconds(30));

        stopping.IsSet.ShouldBeTrue("the stop never came while the slew settled");
        await stop.ShouldNotBeNull().WaitAsync(TimeSpan.FromSeconds(30));
        h.Layer.SideOfPier.ShouldBe(Other(said));
        log.Decisions("GoTo").ShouldHaveSingleItem();
        log.Mismatches().ShouldBeEmpty();
    }

    // An axis with no step at 90 degrees: it lands some millionths of a degree beyond the pole, where the side reads
    // the other. Beyond is more than 90 in the north, and less in the south, where the axis is counted the other way.
    [Fact]
    public void Landing_a_hair_past_the_pole_is_no_change_of_side()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = new LayerHarness(latitude: latitude, simulator: new SimulatorSettings
            {
                StepsPerRevolution = latitude > 0 ? 12_960_003 : 12_960_001
            });
            Stand(h, Normal(h, 3));
            var log = new Log(h);
            var target = At(h, 3, 90);
            var said = h.Layer.DestinationSideOfPier(target);

            h.Layer.SlewToCoordinates(target);

            h.Layer.SideOfPier.ShouldNotBe(said, "it did not land past the pole");
            log.Decisions("GoTo").ShouldHaveSingleItem()["Asked"].ShouldNotBeEmpty();
            log.Mismatches().ShouldBeEmpty();
        }
    }

    [Fact]
    public void A_GoTo_that_names_a_question_asks_the_mount_no_more_than_another()
    {
        int Sent(double away)
        {
            var (h, target, log) = UpWestOfTheMeridian();
            using var _ = h;
            h.Layer.DestinationSideOfPier(target with { DeclinationDegrees = target.DeclinationDegrees + away });
            var before = h.Link.SentSoFar().Length;
            h.Layer.SlewToCoordinates(target);
            (log.Decisions("GoTo").ShouldHaveSingleItem()["Asked"] != "").ShouldBe(away == 0);
            return h.Link.SentSoFar().Length - before;
        }

        Sent(away: 0).ShouldBe(Sent(away: 1));
    }

    // Whoever keeps the log may fail at each of its lines. The mount does as it is told all the same. This holds the
    // one place that raises Noted, which drops what a handler throws; the next test holds the making of the words.
    [Fact]
    public void A_line_that_cannot_be_written_fails_no_question_GoTo_or_flip()
    {
        var (h, target, _) = UpWestOfTheMeridian();
        using var disposing = h;
        var tried = new ConcurrentQueue<string>();
        h.Layer.Noted += (_, note) =>
        {
            if (!note.Method.StartsWith("GotoSide", StringComparison.Ordinal)) return;
            tried.Enqueue(note.Method);
            throw new InvalidOperationException("The log is full");
        };

        IsAskedSentAndFlipped(h, target);

        tried.ShouldBe([Decision, Decision, Mismatch, Decision]);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_sides")]
    private static extern ref GotoSideLog SidesOf(PointingLayer layer);

    // The words are made before there is anything to raise, so here nothing reaches Noted.
    [Fact]
    public void Words_that_cannot_be_made_fail_no_question_GoTo_or_flip()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var disposing = h;
        var tried = new ConcurrentQueue<string>();
        SidesOf(h.Layer) = new GotoSideLog(h.Geometry, h.Clock.Time, (method, _, _) =>
        {
            tried.Enqueue(method);
            throw new FormatException("The words cannot be made");
        });

        IsAskedSentAndFlipped(h, target);

        tried.ShouldBe([Decision, Decision, Mismatch, Request, Decision, Result]);
        log.Notes(Decision).ShouldBeEmpty();
    }

    // A question, a GoTo that ends on another side than it was told, and a flip back.
    private static void IsAskedSentAndFlipped(LayerHarness h, EquatorialCoordinates target)
    {
        var up = h.Layer.SideOfPier;

        h.Layer.DestinationSideOfPier(target).ShouldBe(up);
        Choose(h, GotoSide.Normal);
        h.Layer.SlewToCoordinates(target);
        h.Layer.SideOfPier.ShouldBe(Other(up));
        h.ErrorArcseconds(target).ShouldBeLessThan(20);
        h.Layer.SideOfPier = up;
        h.WaitWhileSlewing();

        h.Layer.SideOfPier.ShouldBe(up);
        h.Layer.LastError.ShouldBeNull();
        h.Faults.ShouldBeEmpty();
    }

    // ---- Flips -------------------------------------------------------------------------------------------

    [Fact]
    public void A_flip_request_and_its_result_share_an_id()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, _, log) = UpWestOfTheMeridian(latitude: latitude);
            using var disposing = h;
            var from = h.Layer.SideOfPier;

            using (Caller.Named("Ascom|7")) h.Layer.SideOfPier = Other(from);
            h.WaitWhileSlewing();

            var request = log.Lines(Request, RequestFields).ShouldHaveSingleItem();
            var result = log.Lines(Result, ResultFields).ShouldHaveSingleItem();
            output.WriteLine(log.Notes(Request)[0].Message);
            output.WriteLine(log.Notes(Result)[0].Message);
            request["Caller"].ShouldBe("Ascom|7");
            result["Id"].ShouldBe(request["Id"]);
            log.Decisions("Flip").ShouldHaveSingleItem()["Id"].ShouldBe(request["Id"]);
            (result["From"], result["To"]).ShouldBe((Name(from), Name(Other(from))));
            result["Ended"].ShouldBe("completed");
            Number(result["Seconds"]).ShouldBeGreaterThan(1);
            log.Notes(Result)[0].Level.ShouldBe(NoteLevel.Information);
        }
    }

    [Theory]
    [InlineData("Flip")]
    [InlineData("NoChange")]
    [InlineData("Refused")]
    public void A_write_of_SideOfPier_says_what_came_of_it(string result)
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude);
            // Past the west limit of 15 degrees: the allowance is for a mount with its counterweight up.
            const double hourAngle = 18.0 / 15;
            Stand(h, result == "Refused" ? Normal(h, hourAngle) : Up(h, hourAngle));
            var log = new Log(h);
            var from = h.Layer.SideOfPier;
            var asked = result == "NoChange" ? from : Other(from);

            var refused = Record.Exception(() => h.Layer.SideOfPier = asked);
            h.WaitWhileSlewing();

            (refused is not null).ShouldBe(result == "Refused");
            var line = log.Lines(Request, RequestFields).ShouldHaveSingleItem();
            output.WriteLine(log.Notes(Request)[0].Message);
            log.Notes(Request)[0].Level.ShouldBe(NoteLevel.Information);
            line["Result"].ShouldBe(result);
            line["Why"].ShouldBe(refused?.Message ?? "");
            (line["Asked"], line["Side"]).ShouldBe((Name(asked), Name(from)));
            Number(line["HA"]).ShouldBe(hourAngle, 0.001);
            (line["InFlipLimits"], line["InAllowance"]).ShouldBe(("False", $"{result != "Refused"}"));
            log.Notes(Result).Length.ShouldBe(result == "Flip" ? 1 : 0);
        }
    }

    [Theory]
    [InlineData("aborted")]
    [InlineData("fault")]
    [InlineData("limit")]
    public async Task A_flip_that_was_aborted_or_stopped_is_a_warning(string how)
    {
        using var h = Harness(GotoSide.KeepCurrent, 44, trackingLimit: 0);
        // Over in the mount's settle time the meridian limit is passed, if the flip is to end counterweight up.
        Stand(h, how == "limit" ? Normal(h, 14.7 / 15) : Up(h, 3.0 / 15));
        var log = new Log(h);
        var from = h.Layer.SideOfPier;
        if (how == "limit")
        {
            h.Layer.SlewSettleTime = TimeSpan.FromSeconds(100);
            h.Layer.SideOfPier = Other(from);
            h.WaitWhileSlewing();
        }
        else
        {
            await StoppedOnceOver(h, from, log,
                how == "fault" ? () => h.Layer.ReportFault("Lost") : h.Layer.AbortSlew);
        }

        var line = log.Lines(Result, ResultFields).ShouldHaveSingleItem();
        output.WriteLine(log.Notes(Result)[0].Message);
        log.Notes(Result)[0].Level.ShouldBe(NoteLevel.Warning);
        line["Ended"].ShouldBe(how);
        line["Id"].ShouldBe(log.Lines(Request, RequestFields).ShouldHaveSingleItem()["Id"]);
        (line["From"], line["To"]).ShouldBe((Name(from), Name(Other(from))));
    }

    // A flip that is polled as it goes, held once a poll has seen it on the other side, and stopped there.
    private static async Task StoppedOnceOver(LayerHarness h, PierSide from, Log log, Action stop)
    {
        using var over = new ManualResetEventSlim();
        h.OnPause = _ =>
        {
            if (over.IsSet) return;
            Poll(h);
            if (h.Layer.SideOfPier == from) return;
            h.Run.Reset();
            over.Set();
        };
        h.Layer.SideOfPier = Other(from);
        over.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the flip never came to the other side");

        var stopping = Task.Run(stop);
        SpinWait.SpinUntil(() => log.Notes(Result).Length > 0, TimeSpan.FromSeconds(30)).ShouldBeTrue("no result");
        // The stop then waits for the axes, for which the clock must run again.
        h.Run.Set();
        await stopping.WaitAsync(TimeSpan.FromSeconds(30));
    }

    // One poll of the server's.
    private static void Poll(LayerHarness h)
    {
        var sent = h.Clock.GetTimestamp();
        h.Layer.Update(h.Position(), sent);
    }

    // ---- Syncs and a changed side ------------------------------------------------------------------------

    // From 2 degrees east to 3 west, under the option by which a GoTo there would change side.
    [Fact]
    public void A_sync_says_the_side_it_kept_and_how_far_each_axis_moved()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.Normal, latitude);
            Stand(h, Normal(h, -2.0 / 15));
            var log = new Log(h);
            var side = Name(h.Layer.SideOfPier);
            var before = h.Position();

            h.Layer.SyncToCoordinates(At(h, 3.0 / 15, 21));

            var after = h.Position();
            var line = log.Lines("SyncSide", SyncFields).ShouldHaveSingleItem();
            output.WriteLine(log.Notes("SyncSide")[0].Message);
            (line["Before"], line["Kept"]).ShouldBe((side, side));
            Name(h.Layer.SideOfPier).ShouldBe(side);
            Math.Abs(Number(line["Axis1"])).ShouldBe(5, 0.01);
            Number(line["Axis1"]).ShouldBe(after.Axis1Degrees - before.Axis1Degrees, 0.05);
            Math.Abs(Number(line["Axis2"])).ShouldBe(1, 0.01);
            Number(line["Axis2"]).ShouldBe(after.Axis2Degrees - before.Axis2Degrees, 0.01);
        }
    }

    [Fact]
    public void A_changed_side_is_written_with_GSServers_line_still_beside_it()
    {
        foreach (var latitude in Latitudes)
        {
            var (h, _, log) = UpWestOfTheMeridian(latitude: latitude);
            using var disposing = h;
            var (from, up) = (h.Layer.SideOfPier, h.Position());
            h.OnPause = _ => Poll(h);

            h.Layer.SideOfPier = Other(from);
            h.WaitWhileSlewing();
            h.OnPause = null;
            // And back with no slew: the mount is told that it is there.
            h.Layer.ReSyncToPark(up);
            h.Clock.Advance(0.5);
            Poll(h);

            var lines = log.Lines(Changed, ChangedFields);
            foreach (var note in log.Notes(Changed)) output.WriteLine(note.Message);
            lines.Select(line => (line["From"], line["To"])).ShouldBe(
                [(Name(from), Name(Other(from))), (Name(Other(from)), Name(from))]);
            (lines[0]["Slewing"], lines[0]["Slew"]).ShouldBe(("True", log.Decisions("Flip")[0]["Id"]));
            (lines[1]["Slewing"], lines[1]["Slew"]).ShouldBe(("False", ""));
            Number(lines[1]["Axis2"]).ShouldBe(up.Axis2Degrees, 0.001);
            // The first look at the mount is no change, but has always had GSServer's line.
            log.Notes("set_IsSideOfPier").Select(note => note.Message.Split('|')[0])
                .ShouldBe([Name(from), Name(Other(from)), Name(from)]);
        }
    }

    // ---- The way to the meridian limit -------------------------------------------------------------------

    // Tracking, counterweight up, this many minutes short of the limit, which is 15 degrees west.
    private static void StandShortOfTheLimit(LayerHarness h, double minutes) =>
        Stand(h, Up(h, (15 - minutes * 60 * 15.041 / 3600) / 15));

    [Fact]
    public void The_headroom_is_written_as_it_passes_the_margin_five_minutes_and_the_limit()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude, trackingLimit: 0);
            var log = new Log(h);
            StandShortOfTheLimit(h, 11);

            h.Elapse(12 * 60, 5);

            foreach (var note in log.Notes(Headroom)) output.WriteLine(note.Message);
            var lines = log.Lines(Headroom, HeadroomFields);
            lines.Select(line => line["Stage"]).ShouldBe(["Margin", "FiveMinutes", "Limit"]);
            lines.ShouldAllBe(line => line["Action"] == "StopTracking");
            Number(lines[0]["Minutes"]).ShouldBe(9.95, 0.051);
            Number(lines[1]["Minutes"]).ShouldBe(4.95, 0.051);
            Number(lines[2]["Minutes"]).ShouldBe(0);
            log.Notes(Headroom).Select(note => note.Level)
                .ShouldBe([NoteLevel.Information, NoteLevel.Information, NoteLevel.Warning]);
            h.Faults.ShouldHaveSingleItem();

            // Back above five minutes only: that stage is passed anew, and the margin is not.
            StandShortOfTheLimit(h, 7);
            h.Elapse(3 * 60, 5);
            log.Lines(Headroom, HeadroomFields).Skip(3).Select(line => line["Stage"]).ShouldBe(["FiveMinutes"]);

            // Seconds above it, as a small correction may take it, is not above it.
            StandShortOfTheLimit(h, 5.2);
            h.Elapse(60, 5);
            log.Notes(Headroom).Length.ShouldBe(4);
        }
    }

    [Fact]
    public void A_GoTo_that_ends_within_five_minutes_of_the_limit_that_stopped_the_mount_is_told_of()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude, margin: 0, trackingLimit: 0);
            var log = new Log(h);
            string[] Stages() => [.. log.Lines(Headroom, HeadroomFields).Select(line => line["Stage"])];
            void GoToShortOfTheLimit(double minutes)
            {
                h.Layer.Tracking = true;
                h.Layer.SlewToCoordinates(At(h, (15 - minutes * 60 * 15.041 / 3600) / 15));
                Letter(h).ShouldBe('U');
                h.Elapse(60, 5);
            }
            StandShortOfTheLimit(h, 1);
            h.Elapse(120, 5);
            Stages().ShouldBe(["FiveMinutes", "Limit"]);

            GoToShortOfTheLimit(4);
            Stages().ShouldBe(["FiveMinutes", "Limit", "FiveMinutes"]);

            // Above every stage there is nothing to tell of.
            GoToShortOfTheLimit(8);
            Stages().Length.ShouldBe(3);
        }
    }

    [Fact]
    public void With_limits_off_no_headroom_is_written()
    {
        using var h = Harness(GotoSide.KeepCurrent, 44, trackingLimit: 0, more: o => o with { LimitsOn = false });
        var log = new Log(h);
        StandShortOfTheLimit(h, 11);

        h.Elapse(12 * 60, 5);

        // Past where all three would have been.
        h.Layer.Tracking.ShouldBeTrue();
        h.Geometry.DegreesAheadToHourAngleLimit(h.Position().Axis1Degrees, 0).ShouldBeLessThan(0);
        log.Notes(Headroom).ShouldBeEmpty();
    }

    // ---- The settings ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_line_of_settings_changed_during_a_slew_is_written_when_they_are_taken_up()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;
        using var held = new ManualResetEventSlim();
        h.OnPause = _ =>
        {
            h.Run.Reset();
            held.Set();
        };
        var slew = h.Layer.SlewToCoordinatesAsync(target);
        held.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue("the slew never waited");

        h.Layer.Reconfigure(h.Layer.Options with { TrackingLimitMarginMinutes = 20 });
        h.Layer.NoteSideSettings("Roof");
        h.Layer.Options.TrackingLimitMarginMinutes.ShouldBe(10, "the slew did not hold the change back");
        h.OnPause = null;
        h.Run.Set();
        await slew.WaitAsync(TimeSpan.FromSeconds(30));
        h.Layer.Update();

        var line = log.Notes("GotoSideSettings").ShouldHaveSingleItem().Message;
        line.ShouldContain("|Margin|20.0000|");
        line.ShouldContain("|Park|Roof|");
    }

    // ---- What writes nothing -----------------------------------------------------------------------------

    [Fact]
    public void A_preview_a_spiral_check_and_whether_a_flip_is_offered_write_nothing()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;

        h.Layer.SlewProblem(target).ShouldBeNull();
        h.Layer.PreviewSlew(target).Side.ShouldBe(h.Layer.SideOfPier);
        h.Layer.DestinationSideOfPier(target, GotoSide.KeepCurrent).ShouldBe(h.Layer.SideOfPier);
        h.Layer.CanFlipSideOfPier(h.Position()).ShouldBeTrue();

        log.Decisions().ShouldBeEmpty();
        // Nor is any of them a question that a GoTo could name.
        h.Layer.SlewToCoordinates(target);
        log.Decisions().ShouldHaveSingleItem()["Asked"].ShouldBeEmpty();
    }

    // ---- The guard ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, LimitAction.StopTracking)]
    [InlineData(true, LimitAction.Nothing)]
    public void With_no_guard_in_force_the_line_says_inactive(bool on, LimitAction action)
    {
        var (h, target, log) = UpWestOfTheMeridian(more: o => o with { LimitsOn = on, MeridianAction = action });
        using var _ = h;

        h.Layer.DestinationSideOfPier(target);
        h.Layer.SlewToCoordinates(target);

        log.Decisions().Select(line => line["Guard"]).ShouldBe(["Inactive", "Inactive"]);
        // To the limit itself: with nothing done there, no more is allowed.
        Number(log.Decisions()[0]["AheadOther"]).ShouldBe(10 / 15.041 * 60, 0.2);
    }

    [Fact]
    public void With_the_margin_at_nothing_the_guard_is_off_and_the_minutes_are_still_those_of_the_gauge()
    {
        var (h, target, log) = UpWestOfTheMeridian(margin: 0);
        using var _ = h;

        h.Layer.SlewToCoordinates(target);

        var line = log.Decisions().ShouldHaveSingleItem();
        line["Guard"].ShouldBe("Off");
        Number(line["AheadOther"]).ShouldBe(h.Layer.Meridian(h.Position())!.SecondsLeft!.Value / 60, 1);
    }

    // ---- Who asked ---------------------------------------------------------------------------------------

    [Fact]
    public async Task The_line_names_who_asked()
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;

        Task slew;
        using (Caller.Named("Ascom|7"))
        {
            h.Layer.DestinationSideOfPier(target);
            slew = h.Layer.SlewToCoordinatesAsync(target);
        }
        await slew.WaitAsync(TimeSpan.FromSeconds(30));
        using (Caller.Named("Api|8")) h.Layer.SideOfPier = Other(h.Layer.SideOfPier);
        h.WaitWhileSlewing();
        h.Layer.SlewToCoordinates(target);

        log.Decisions().Select(line => (line["Kind"], line["Caller"])).ShouldBe(
            [("Question", "Ascom|7"), ("GoTo", "Ascom|7"), ("Flip", "Api|8"), ("GoTo", "Server")]);
    }

    [Theory]
    [InlineData("Spiral", GotoSide.KeepCurrent, "SpiralKeepSide")]
    [InlineData("Spiral", null, "")]
    [InlineData("Page", GotoSide.KeepCurrent, "")]
    [InlineData("Drift", GotoSide.Normal, "")]
    public async Task A_spiral_point_says_it_kept_its_side(string caller, GotoSide? rule, string flags)
    {
        var (h, target, log) = UpWestOfTheMeridian();
        using var _ = h;

        Task slew;
        using (Caller.Named(caller))
            slew = rule is { } side
                ? h.Layer.SlewToCoordinatesAsync(target, side)
                : h.Layer.SlewToCoordinatesAsync(target);
        await slew.WaitAsync(TimeSpan.FromSeconds(30));

        var line = log.Decisions().ShouldHaveSingleItem();
        line["Flags"].ShouldBe(flags);
        line["Caller"].ShouldBe(caller);
        // A rule of the caller's is used without the guard.
        line["Guard"].ShouldBe(rule is null ? "On" : "Off");
    }

    // ---- Other ways to go --------------------------------------------------------------------------------

    [Fact]
    public void A_slew_to_altitude_and_azimuth_has_its_line_too()
    {
        var (h, target, log) = UpWestOfTheMeridian(GotoSide.Normal);
        using var _ = h;
        h.Layer.DestinationSideOfPier(target);
        h.Layer.Tracking = false;
        var place = CoordinateTransforms.ToHorizontal(5.0 / 15, 20, 44);

        h.Layer.SlewToAltAz(place);

        var line = log.Decisions("GoTo").ShouldHaveSingleItem();
        line["Reason"].ShouldBe("Normal");
        line["Chosen"].ShouldBe(Name(h.Layer.SideOfPier));
        line["Guard"].ShouldBe("Off");
        line["Asked"].ShouldBeEmpty();
        Number(line["HA"]).ShouldBe(5.0 / 15, 0.001);
        Number(line["Dec"]).ShouldBe(20, 0.001);
    }

    [Theory]
    [InlineData(AlignmentMode.Polar)]
    [InlineData(AlignmentMode.AltAz)]
    public void A_mount_with_no_choice_has_a_line_with_what_it_lacks_left_empty(AlignmentMode mode)
    {
        using var h = new LayerHarness(mode, 44);
        h.Layer.Tracking = true;
        var log = new Log(h);
        var target = h.At(-2, 20);

        var said = h.Layer.DestinationSideOfPier(target);
        h.Layer.SlewToCoordinates(target);

        log.Decisions().Select(line => line["Kind"]).ShouldBe(["Question", "GoTo"]);
        foreach (var line in log.Decisions())
        {
            line["Reason"].ShouldBe("OutsideLimits");
            line["Other"].ShouldBe("||");
            line["Sky"].ShouldBeEmpty();
            line["AheadNormal"].ShouldBeEmpty();
            line["Guard"].ShouldBe("Off");
            line["Chosen"].ShouldBe(Name(said));
        }
        log.Mismatches().ShouldBeEmpty();
    }

    [Fact]
    public void A_move_of_one_axis_and_a_park_have_no_line()
    {
        var (h, _, log) = UpWestOfTheMeridian();
        using var disposing = h;

        h.Layer.MoveAxisTo(Axis.Axis2, h.Position().Axis2Degrees + 2);
        h.WaitWhileSlewing();
        h.Layer.Park();
        h.WaitWhileSlewing();

        h.Layer.AtPark.ShouldBeTrue();
        log.Decisions().ShouldBeEmpty();
    }
}
