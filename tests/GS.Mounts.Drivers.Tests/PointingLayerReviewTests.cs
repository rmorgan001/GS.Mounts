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

/// <summary>Faults found by the review of 2026-11-27.</summary>
public sealed class PointingLayerReviewTests
{
    [Theory]
    [InlineData(AlignmentMode.GermanPolar)]
    [InlineData(AlignmentMode.AltAz)]
    public void The_mount_tracks_while_a_slew_settles(AlignmentMode mode)
    {
        using var h = new LayerHarness(mode);
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(30);
        var target = h.At(1, 20);

        h.SlewTo(target);

        // A mount left standing for the settle time would be 450 arcseconds behind.
        h.ErrorArcseconds(target).ShouldBeLessThan(20);
    }

    // The sky formulae repeat every turn; the cables do not.
    [Theory]
    [InlineData(450)]
    [InlineData(-270)]
    [InlineData(3690)]
    public void A_German_axis_cannot_be_sent_turns_away(double degrees)
    {
        using var h = new LayerHarness();
        h.Link.Sent.Clear();

        var refused = Should.Throw<SlewException>(() => h.Layer.MoveAxisTo(Axis.Axis1, degrees));

        refused.Reason.ShouldBe(SlewFailure.Unreachable);
        h.Link.Sent.ShouldNotContain(c => c.StartsWith("gototarget"));
    }

    [Theory]
    [InlineData("abort")]
    [InlineData("stop axis")]
    public async Task A_stopped_slew_counts_as_slewing_until_the_axes_are_at_rest(string stop)
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Run.Reset();
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(3, 20));
        h.Clock.Advance(3);
        var seen = new List<bool>();
        h.Link.Sending = command =>
        {
            // The stop is waiting for an axis to come to rest.
            if (slew.IsCompleted && command.StartsWith("axisstatus")) seen.Add(h.Layer.Slewing);
        };

        await h.Interrupt(slew, () =>
        {
            if (stop == "abort") h.Layer.AbortSlew();
            else h.Layer.StopAxis(Axis.Axis1, instant: false);
        });

        seen.ShouldNotBeEmpty();
        seen.ShouldAllBe(slewing => slewing);
        h.Layer.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void A_fault_marks_when_the_motion_ended()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        h.Clock.Advance(1);

        h.Layer.ReportFault("lost");

        h.Layer.SettledTimestamp.ShouldBe(h.Clock.GetTimestamp());
    }
}
