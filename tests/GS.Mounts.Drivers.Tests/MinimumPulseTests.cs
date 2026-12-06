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
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A guide pulse shorter than the least the mount can use is left out, as GSServer's minimum pulse.</summary>
public sealed class MinimumPulseTests
{
    private static LayerHarness Tracking(Func<GS.Mounts.Core.Pointing.PointingOptions, GS.Mounts.Core.Pointing.PointingOptions>? options = null)
    {
        var h = new LayerHarness(options: options);
        h.Layer.Tracking = true;
        return h;
    }

    [Theory]
    [InlineData(GuideDirection.East, 19, false)]
    [InlineData(GuideDirection.East, 20, true)]
    [InlineData(GuideDirection.West, 10, false)]
    [InlineData(GuideDirection.North, 19, false)]
    [InlineData(GuideDirection.South, 20, true)]
    public void The_usual_least_is_20_milliseconds(GuideDirection direction, int milliseconds, bool sent)
    {
        using var h = Tracking();

        h.Layer.PulseGuide(direction, milliseconds);

        h.Pulses.Started.Count.ShouldBe(sent ? 1 : 0);
    }

    [Fact]
    public void Each_axis_has_its_own_least()
    {
        using var h = Tracking(o => o with { MinPulseRaMilliseconds = 100, MinPulseDecMilliseconds = 40 });

        h.Layer.PulseGuide(GuideDirection.East, 99);
        h.Layer.PulseGuide(GuideDirection.North, 39);
        h.Pulses.Started.ShouldBeEmpty();

        h.Layer.PulseGuide(GuideDirection.East, 100);
        h.Layer.PulseGuide(GuideDirection.North, 40);
        h.Pulses.Started.Select(p => p.Axis).ShouldBe([Axis.Axis1, Axis.Axis2]);
    }

    [Fact]
    public void A_declination_pulse_lengthened_by_backlash_is_measured_after_it()
    {
        // A reversal at this rate takes 200 ms to take up, so a 10 ms pulse is long enough then.
        using var h = Tracking(o => o with { DecBacklashSteps = 1000, MinPulseDecMilliseconds = 100 });
        h.Layer.PulseGuide(GuideDirection.North, 100);
        h.Pulses.Finish(Axis.Axis2);
        h.Pulses.Started.Clear();

        h.Layer.PulseGuide(GuideDirection.South, 10);

        h.Pulses.Started.Count.ShouldBe(1);
    }

    [Fact]
    public void A_pulse_left_out_leaves_the_axis_free_for_the_next()
    {
        using var h = Tracking(o => o with { MinPulseDecMilliseconds = 50 });

        h.Layer.PulseGuide(GuideDirection.North, 10);
        h.Layer.PulseGuide(GuideDirection.North, 100);

        h.Pulses.Started.Single().Milliseconds.ShouldBe(100);
    }
}