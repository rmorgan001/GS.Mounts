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
}
