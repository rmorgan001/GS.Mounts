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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Asking whether a slew would be refused, without making it: the drift alignment asks before it confirms.</summary>
public sealed class PointingLayerSlewProblemTests
{
    [Fact]
    public void A_target_the_mount_can_reach_has_no_problem()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        h.Layer.SlewProblem(h.At(0, 10)).ShouldBeNull();
    }

    [Fact]
    public void Nothing_moved_by_asking()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        var before = h.Position();

        h.Layer.SlewProblem(h.At(2, 10));

        h.Layer.Slewing.ShouldBeFalse();
        h.Position().ShouldBe(before);
    }

    [Fact]
    public void Tracking_off_is_a_problem_that_says_so()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = false;

        h.Layer.SlewProblem(h.At(0, 10))!.ShouldContain("Tracking");
    }

    [Fact]
    public void A_target_out_of_range_is_a_problem()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        h.Layer.SlewProblem(new EquatorialCoordinates(25, 0)).ShouldNotBeNull();
        h.Layer.SlewProblem(new EquatorialCoordinates(5, 95)).ShouldNotBeNull();
    }

    [Fact]
    public void A_target_below_the_horizon_limit_is_a_problem_and_the_slew_would_be_refused_too()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Layer.Reconfigure(h.Layer.Options with { HorizonLimitsSlews = true, MinimumAltitudeDegrees = 10 });
        // On the meridian at declination -80 from latitude 51.5 the star is well below the horizon.
        var low = h.At(0, -80);

        var problem = h.Layer.SlewProblem(low);

        problem.ShouldNotBeNull();
        Should.Throw<SlewException>(() => h.Layer.SlewToCoordinatesAsync(low)).Message.ShouldBe(problem);
    }

    [Fact]
    public void What_it_allows_the_slew_makes()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        var target = h.At(1, 30);

        h.Layer.SlewProblem(target).ShouldBeNull();

        Should.NotThrow(() => h.Layer.SlewToCoordinates(target));
    }

    // From the counterweight-up side at 4 and at 13 degrees west, with the limit at 15 and ten minutes wanted before it.
    [Fact]
    public void A_preview_says_the_side_the_reason_and_whether_the_guard_changed_it()
    {
        foreach (var latitude in GotoSideLayerTests.Latitudes)
        foreach (var (west, reason, up, guarded) in new[]
                 {
                     (5.0, SideReason.KeepCurrent, true, false), (14.0, SideReason.Guard, false, true)
                 })
        {
            using var h = GotoSideLayerTests.Harness(GotoSide.KeepCurrent, latitude, trackingLimit: 0);
            GotoSideLayerTests.Stand(h, GotoSideLayerTests.Up(h, (west - 1) / 15));
            var target = GotoSideLayerTests.At(h, west / 15);

            var preview = h.Layer.PreviewSlew(target);
            h.Layer.SlewToCoordinates(target);

            preview.ShouldBe(new SlewPreview(
                null, h.Layer.SideOfPier, up, reason, guarded, preview.MinutesAhead, TurnsOver: !up),
                $"{west} {latitude}");
            GotoSideLayerTests.Letter(h).ShouldBe(up ? 'U' : 'N', $"{west} {latitude}");
            // The ten degrees left on the side that is kept, at 15.04 degrees an hour.
            if (up) preview.MinutesAhead.ShouldNotBeNull().ShouldBe(39.9, 0.1);
        }
    }

    // The side read at the pole turns on a hair, so a GoTo to one half of the sky would seem a flip.
    [Fact]
    public void From_home_no_GoTo_is_said_to_turn_the_mount_over()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        var (east, west) = (h.Layer.PreviewSlew(h.At(-2, 20)), h.Layer.PreviewSlew(h.At(2, 20)));

        east.Side.ShouldNotBe(west.Side);
        (east.TurnsOver, west.TurnsOver).ShouldBe((false, false));
    }

    [Fact]
    public void A_preview_of_a_target_that_would_be_refused_says_why_and_moves_nothing()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Layer.Reconfigure(h.Layer.Options with { HorizonLimitsSlews = true, MinimumAltitudeDegrees = 10 });
        var low = h.At(0, -80);
        var before = h.Position();

        var preview = h.Layer.PreviewSlew(low);

        h.Layer.Slewing.ShouldBeFalse();
        h.Position().ShouldBe(before);
        var why = Should.Throw<SlewException>(() => h.Layer.SlewToCoordinatesAsync(low)).Message;
        preview.ShouldBe(new SlewPreview(why, PierSide.Unknown, false, null, false, null));
    }
}
