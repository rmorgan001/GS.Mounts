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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>The times the pointing layer notes on a guide pulse, for the pulse timings.</summary>
public sealed class PulseStampTests
{
    private static LayerHarness Tracking(AlignmentMode mode = AlignmentMode.GermanPolar)
    {
        var h = new LayerHarness(mode);
        h.Layer.Tracking = true;
        return h;
    }

    [Fact]
    public void The_lock_is_stamped_after_the_time_the_request_arrived()
    {
        using var h = Tracking();
        var arrived = h.Clock.GetTimestamp();
        h.Clock.Advance(0.030);

        h.Layer.PulseGuide(GuideDirection.East, 100, receivedTicks: arrived);

        var (received, locked) = h.Pulses.Stamps.ShouldHaveSingleItem();
        received.ShouldBe(arrived);
        h.Clock.GetElapsedTime(received, locked).TotalMilliseconds.ShouldBe(30, 1e-6);
    }

    [Fact]
    public void A_pulse_with_no_arrival_time_is_stamped_when_the_layer_has_it()
    {
        using var h = Tracking();

        h.Layer.PulseGuide(GuideDirection.North, 100);

        var (received, locked) = h.Pulses.Stamps.ShouldHaveSingleItem();
        received.ShouldBeGreaterThan(0);
        locked.ShouldBeGreaterThanOrEqualTo(received);
    }

    [Fact]
    public void A_pulse_left_out_for_being_too_short_is_counted_with_its_axis()
    {
        using var h = Tracking();
        var seen = new List<UntimedPulse>();
        h.Layer.PulseUntimed += seen.Add;

        h.Layer.PulseGuide(GuideDirection.North, 5);
        h.Layer.PulseGuide(GuideDirection.East, 5);

        h.Pulses.Started.ShouldBeEmpty();
        seen.Select(p => (p.Axis, p.Kind)).ShouldBe([(Axis.Axis2, UntimedPulseKind.Refused), (Axis.Axis1, UntimedPulseKind.Refused)]);
    }

    [Fact]
    public void A_pulse_with_tracking_off_is_counted_and_refused()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = false;
        var seen = new List<UntimedPulse>();
        h.Layer.PulseUntimed += seen.Add;

        Should.Throw<InvalidOperationException>(() => h.Layer.PulseGuide(GuideDirection.West, 100));

        seen.ShouldHaveSingleItem().ShouldBe(new UntimedPulse(Axis.Axis1, UntimedPulseKind.Refused, seen[0].ReceivedTicks, 0));
        h.Pulses.Started.ShouldBeEmpty();
    }

    [Fact]
    public void A_chosen_pulse_that_would_pass_a_limit_is_counted_and_refused()
    {
        using var h = new LayerHarness(slot: s => s with { Limits = new LimitSettings(10, 45, 45) });
        h.Layer.Tracking = true;
        h.Layer.SlewToCoordinates(h.At(-0.2, -26));
        var seen = new List<UntimedPulse>();
        h.Layer.PulseUntimed += seen.Add;

        Should.Throw<InvalidOperationException>(() => h.Layer.PulseGuide(GuideDirection.South, 1000, 4));

        seen.Select(p => p.Kind).ShouldBe([UntimedPulseKind.Refused]);
    }

    [Fact]
    public void A_pulse_that_ran_is_not_reported_as_untimed()
    {
        using var h = Tracking();
        var seen = new List<UntimedPulse>();
        h.Layer.PulseUntimed += seen.Add;

        h.Layer.PulseGuide(GuideDirection.East, 100);

        seen.ShouldBeEmpty();
    }

    [Fact]
    public void An_altitude_azimuth_pulse_has_only_the_wait_for_the_lock()
    {
        using var h = Tracking(AlignmentMode.AltAz);
        var seen = new List<UntimedPulse>();
        h.Layer.PulseUntimed += seen.Add;
        var arrived = h.Clock.GetTimestamp();
        h.Clock.Advance(0.012);

        h.Layer.PulseGuide(GuideDirection.North, 100, receivedTicks: arrived);

        var pulse = seen.ShouldHaveSingleItem();
        (pulse.Axis, pulse.Kind, pulse.ReceivedTicks).ShouldBe((Axis.Axis2, UntimedPulseKind.Target, arrived));
        h.Clock.GetElapsedTime(pulse.ReceivedTicks, pulse.LockedTicks).TotalMilliseconds.ShouldBe(12, 1e-6);
        h.Pulses.Started.ShouldBeEmpty();
    }
}
