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

/// <summary>Guide pulses at a speed of the caller's choosing, which can be fast and long.</summary>
public sealed class ChosenPulseTests
{
    // On the meridian at declination -26 from 51.5 north: some 12.5 degrees up, with a limit of 10.
    private static LayerHarness NearTheHorizon()
    {
        var h = new LayerHarness(slot: s => s with { Limits = new LimitSettings(10, 45, 45) });
        h.Layer.Tracking = true;
        h.Layer.SlewToCoordinates(h.At(-0.2, -26));
        return h;
    }

    [Fact]
    public void A_fast_pulse_that_would_pass_a_limit_is_refused()
    {
        using var h = NearTheHorizon();

        Should.Throw<InvalidOperationException>(() => h.Layer.PulseGuide(GuideDirection.South, 1000, 4))
            .Message.ShouldContain("limit");
        h.Pulses.Started.ShouldBeEmpty();
    }

    [Fact]
    public void One_that_goes_away_from_the_limit_is_sent()
    {
        using var h = NearTheHorizon();

        h.Layer.PulseGuide(GuideDirection.North, 1000, 4);

        h.Pulses.Started.ShouldHaveSingleItem();
    }

    // So that a slew it ends is announced as stopped, not as complete.
    [Fact]
    public void Stopping_one_axis_during_a_slew_is_an_abort_and_otherwise_nothing()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        var said = new List<MountAnnouncement>();
        h.Layer.Commanded += (_, what) => said.Add(what);

        h.Layer.StopAxis(Axis.Axis1, instant: false);
        said.ShouldBeEmpty();

        h.Layer.Tracking = true; // stopping an axis ended it
        // Held where it is, or the slew may be over before it is stopped.
        h.Run.Reset();
        _ = h.Layer.SlewToCoordinatesAsync(h.At(1, 20));
        h.Layer.StopAxis(Axis.Axis1, instant: false);

        said.ShouldBe([MountAnnouncement.Abort]);
    }

    [Fact]
    public void A_speed_above_the_mounts_says_what_it_can_do()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;

        Should.Throw<ArgumentOutOfRangeException>(() => h.Layer.PulseGuide(GuideDirection.North, 100, 19))
            .Message.ShouldContain("at most");
    }
}
