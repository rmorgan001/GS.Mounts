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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;
using Xunit.Abstractions;
using static GS.Mounts.Drivers.Tests.GotoSideLayerTests;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A mount tracking to the meridian limit, counterweight up, that nothing has asked to flip.</summary>
public sealed class FlipOverdueTests(ITestOutputHelper output)
{
    // The west limit of the harness, and what the mount tracks in a minute.
    private const double LimitDegrees = 15;
    private const double DegreesPerMinute = 60 * 15.041 / 3600;

    private static double HoursAt(double minutesLeft) => (LimitDegrees - minutesLeft * DegreesPerMinute) / 15;

    private static double? Given(LayerHarness h) => h.Layer.FlipOverdueMinutes(h.Position());

    [Fact]
    public void On_the_pre_flip_side_inside_the_margin_the_minutes_left_are_given()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude, margin: 10, trackingLimit: 0);
            Stand(h, Up(h, HoursAt(11)));
            Given(h).ShouldBeNull();

            Stand(h, Up(h, HoursAt(7)));
            Given(h).ShouldNotBeNull().ShouldBe(7, 0.05);
            h.Elapse(3 * 60, 5);
            Given(h).ShouldNotBeNull().ShouldBe(4, 0.05);

            // Tracking allowed past the limit counts as time left.
            using var allowed = Harness(GotoSide.KeepCurrent, latitude, margin: 10, trackingLimit: 1);
            Stand(allowed, Up(allowed, HoursAt(4)));
            Given(allowed).ShouldNotBeNull().ShouldBe(4 + 1 / DegreesPerMinute, 0.05);
        }
    }

    [Fact]
    public void On_the_normal_side_or_with_limits_off_or_tracking_stopped_nothing_is_given()
    {
        foreach (var latitude in Latitudes)
        {
            LayerHarness Near(Func<PointingOptions, PointingOptions>? more = null)
            {
                var h = Harness(GotoSide.KeepCurrent, latitude, margin: 10, trackingLimit: 0, more);
                Stand(h, Up(h, HoursAt(5)));
                return h;
            }

            using var near = Near();
            Given(near).ShouldNotBeNull();
            near.Layer.Tracking = false;
            Given(near).ShouldBeNull("tracking off");
            Stand(near, Normal(near, HoursAt(5)));
            Given(near).ShouldBeNull("the normal side");
            // Six minutes short of a limit of 1 degree, and two short of the meridian: there is nothing to flip yet.
            using var before = Near(o => o with
            {
                Geometry = o.Geometry with { HourAngleLimitWestDegrees = 1 }
            });
            Stand(before, Normal(before, -0.5 / 15));
            Given(before).ShouldBeNull("counterweight down, before the meridian");

            using var off = Near(o => o with { LimitsOn = false });
            Given(off).ShouldBeNull("limits off");
            using var nothing = Near(o => o with { MeridianAction = LimitAction.Nothing });
            Given(nothing).ShouldBeNull("nothing done at the limit");
            using var none = Near(o => o with { TrackingLimitMarginMinutes = 0 });
            Given(none).ShouldBeNull("no margin");
        }
    }

    // A crossing goes on through what leaves the mount on its side, and ends as a flip sets out.
    [Fact]
    public void The_line_is_written_once_for_a_crossing_and_names_who_last_slewed_or_synced()
    {
        foreach (var latitude in Latitudes)
        {
            using var h = Harness(GotoSide.KeepCurrent, latitude, margin: 10, trackingLimit: 0);
            var notes = new ConcurrentQueue<LayerNote>();
            h.Layer.Noted += (_, note) => notes.Enqueue(note);
            LayerNote[] Lines() => [.. notes.Where(note => note.Method == "FlipOverdue")];
            var overdue = new ConcurrentQueue<bool>();
            // As the poll and the watcher of the notices look at a mount that is busy.
            void Watch(TimeSpan _)
            {
                var sent = h.Clock.GetTimestamp();
                var at = h.Position();
                overdue.Enqueue(h.Layer.FlipStaysOverdue(at));
                h.Layer.Update(at, sent);
            }
            Stand(h, Up(h, HoursAt(12)));
            var side = h.Layer.SideOfPier;
            using (Caller.Named("Ascom|7")) h.Layer.SyncToCoordinates(At(h, HoursAt(11)));
            h.Elapse(30, 5);
            Lines().ShouldBeEmpty();

            h.Elapse(2 * 60, 5);

            var line = Lines().ShouldHaveSingleItem();
            output.WriteLine(line.Message);
            line.Level.ShouldBe(NoteLevel.Warning);
            var fields = line.Message.Split('|');
            fields.Where((_, i) => i is 0 or 2 or 4 or 6).ShouldBe(["Minutes", "HA", "Side", "LastMover"]);
            double.Parse(fields[1], CultureInfo.InvariantCulture).ShouldBe(9.95, 0.051);
            double.Parse(fields[3], CultureInfo.InvariantCulture).ShouldBe(HoursAt(9.95), 0.002);
            fields[5].ShouldBe($"pier{side}");
            string.Join('|', fields[7..]).ShouldBe("Ascom|7");
            // The same minutes as the log's other line of the same look.
            notes.First(note => note.Method == "MeridianHeadroom").Message.ShouldStartWith($"Minutes|{fields[1]}|");

            h.OnPause = Watch;
            // Seconds back over the margin.
            h.Layer.SyncToCoordinates(At(h, HoursAt(10.2)));
            h.Elapse(5, 1);
            Given(h).ShouldBeNull();
            h.Layer.MoveAxis(Axis.Axis2, 0.1);
            h.Elapse(2, 0.5);
            h.Layer.FlipStaysOverdue(h.Position()).ShouldBeTrue("a move by command ended it");
            h.Layer.MoveAxis(Axis.Axis2, 0);
            h.WaitWhileSlewing();
            _ = h.Layer.SlewToCoordinatesAsync(At(h, HoursAt(8), 21), GotoSide.KeepCurrent);
            h.WaitWhileSlewing();
            h.Elapse(30, 5);
            h.Layer.SideOfPier.ShouldBe(side);
            overdue.ShouldNotBeEmpty();
            overdue.ShouldAllBe(still => still);
            Lines().Length.ShouldBe(1);

            overdue.Clear();
            using (Caller.Named(Caller.Page)) h.Layer.SideOfPier = Other(side);
            h.WaitWhileSlewing();
            h.OnPause = null;
            overdue.ShouldNotBeEmpty();
            overdue.ShouldAllBe(still => !still);
            h.Elapse(30, 5);
            h.Layer.SideOfPier.ShouldBe(Other(side));
            Given(h).ShouldBeNull();
            Lines().Length.ShouldBe(1);

            // Another crossing.
            Stand(h, Up(h, HoursAt(8)));
            h.Elapse(30, 5);
            Lines().Length.ShouldBe(2);
            Lines()[1].Message.ShouldEndWith("|LastMover|Page");
            h.Faults.ShouldBeEmpty();
        }
    }
}
