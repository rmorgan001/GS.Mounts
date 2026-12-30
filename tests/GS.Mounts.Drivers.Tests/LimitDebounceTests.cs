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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>How many readings past a limit it takes to act on one.</summary>
public sealed class LimitDebounceTests
{
    // Tracking a quarter of a degree short of the 20 degree hour angle limit.
    private static LayerHarness NearTheLimit()
    {
        // These tests are of the limit and not of the guard before it, which would send the second GoTo to the other
        // side of the pier: so there is no margin.
        var h = new LayerHarness(slot: s => s with
        {
            LimitActions = new LimitActionSettings { TrackingLimitMarginMinutes = 0 }
        });
        h.SlewTo(h.At(-0.5, 20));
        h.SlewTo(h.At(19.75 / 15, 20));
        return h;
    }

    [Fact]
    public void A_tracking_mount_is_stopped_by_the_second_reading_past_a_limit()
    {
        using var h = NearTheLimit();
        h.Clock.Advance(120);

        h.Layer.Update();
        h.Layer.Tracking.ShouldBeTrue();
        h.Layer.Update();

        h.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void Two_readings_past_a_limit_must_come_one_after_the_other()
    {
        using var h = NearTheLimit();
        var inside = h.Position();
        h.Clock.Advance(120);
        var past = h.Position();

        h.Layer.Update(past, h.Clock.GetTimestamp());
        h.Layer.Update(inside, h.Clock.GetTimestamp());
        h.Layer.Update(past, h.Clock.GetTimestamp());

        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_reading_past_a_limit_before_a_slew_does_not_count_after_it()
    {
        using var h = NearTheLimit();
        h.Clock.Advance(120);
        var past = h.Position();
        h.Layer.Update(past, h.Clock.GetTimestamp());
        h.Layer.SlewToCoordinates(h.At(-0.5, 20));
        // A slew is not polled here, so nothing has been read since.
        h.Layer.Tracking.ShouldBeTrue();

        h.Layer.Update(past, h.Clock.GetTimestamp());

        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_being_moved_is_stopped_by_the_first_reading_past_a_limit()
    {
        using var h = NearTheLimit();
        h.Layer.MoveAxis(Axis.Axis1, 0.5);
        h.Clock.Advance(5);

        h.Layer.Update();

        h.Faults.ShouldHaveSingleItem();
    }
}