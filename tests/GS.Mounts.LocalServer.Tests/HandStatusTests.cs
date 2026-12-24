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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What the hand control says about limits, guiding and slews that started elsewhere.</summary>
public sealed class HandStatusTests
{
    // ---- Limits ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(45, true, "ok")]
    [InlineData(15.5, true, "ok")]
    [InlineData(15, true, "warn")]
    [InlineData(5.5, true, "warn")]
    [InlineData(5, true, "bad")]
    [InlineData(-2, true, "bad")]
    [InlineData(2, false, "idle")]
    public void The_headroom_is_coloured_as_the_desktops_dial_is(double degrees, bool acts, string band) =>
        HandStatus.HeadroomBand(new LimitHeadroom(LimitKind.HourAngleWest, degrees, acts)).ShouldBe(band);

    [Fact]
    public void Every_reading_is_shown_until_it_is_switched_off_and_what_was_kept_is_read_back()
    {
        HcShownItems.Hidden(null).ShouldBeEmpty();
        HcShownItems.Hidden("").ShouldBeEmpty();
        HcShownItems.Hidden("Axis2, Ra,Bogus,,Headroom").ShouldBe(new[] { "Ra", "Axis2", "Headroom" }, ignoreOrder: true);
        // Kept in the order they are shown, whatever order they were switched off in.
        HcShownItems.Keep(new[] { "Headroom", "Ra", "Axis2" }).ShouldBe("Ra,Axis2,Headroom");
        HcShownItems.All.ShouldBe(new[] { "Ra", "Dec", "Az", "Alt", "PierSide", "Axis1", "Axis2", "Clients", "Headroom", "Tracking" });
    }

    // The question says tracking is as it was and offers "Keep tracking": with tracking off there is neither.
    [Theory]
    [InlineData(false, SlewState.None, false)]
    [InlineData(false, SlewState.MoveAxis, false)]
    [InlineData(false, SlewState.Park, false)]
    [InlineData(true, SlewState.None, true)]
    [InlineData(true, SlewState.MoveAxis, true)]
    [InlineData(true, SlewState.RaDec, true)]
    public void Tracking_off_is_offered_after_a_stop_only_while_there_is_tracking_to_turn_off(
        bool tracking, SlewState slew, bool offered)
    {
        var snapshot = new MountSnapshot(
            1, 0, 0, new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc), default, default, new(5.5, -5.25),
            new(123.5, 45), 6.75, PierSide.West, tracking, TrackingRate.Sidereal, 0, 0, slew, false, true, true,
            false, LinkState.Connected, null);

        HandStatus.OffersTrackingOff(snapshot).ShouldBe(offered);
        HandStatus.OffersTrackingOff(null).ShouldBeFalse();
    }

    [Fact]
    public void No_headroom_is_not_coloured_and_a_distance_is_written_as_the_dial_writes_it()
    {
        HandStatus.HeadroomBand(null).ShouldBe("none");
        HandStatus.HeadroomDistance(new LimitHeadroom(LimitKind.Horizon, 7.26, true)).ShouldBe("7.3°");
        HandStatus.HeadroomDistance(new LimitHeadroom(LimitKind.Horizon, 23.4, true)).ShouldBe("23°");
        HandStatus.HeadroomDistance(new LimitHeadroom(LimitKind.Horizon, -3, true)).ShouldBe("0.0°");
    }

    // The W button of the pad is axis 1, sign +1; the E button is sign -1.
    private const int West = 1, East = -1;

    [Fact]
    public void A_limit_that_has_not_been_reached_blocks_nothing()
    {
        var far = new LimitHeadroom(LimitKind.HourAngleEast, 3.5, true, -1);

        HandStatus.LimitReached(far).ShouldBeNull();
        HandStatus.PadBlocked(East, false, false, far).ShouldBeFalse();
        HandStatus.PadBlocked(West, false, false, far).ShouldBeFalse();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void A_limit_that_is_reached_and_acts_blocks_the_button_that_turns_the_axis_further_into_it(int into)
    {
        // The name of the limit is not what decides: south of the equator the east limit is where the west one is in the north.
        foreach (var kind in new[] { LimitKind.HourAngleEast, LimitKind.HourAngleWest })
        {
            var reached = new LimitHeadroom(kind, -0.2, true, into);

            HandStatus.LimitReached(reached).ShouldBe(kind);
            HandStatus.PadBlocked(into, false, false, reached).ShouldBeTrue();
            HandStatus.PadBlocked(-into, false, false, reached).ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData(false, false, West)]
    [InlineData(true, false, East)]
    [InlineData(false, true, East)]
    [InlineData(true, true, West)]
    public void Each_reversal_turns_which_button_is_blocked_and_both_together_turn_it_back(bool reversed, bool flipped, int blocked)
    {
        var reached = new LimitHeadroom(LimitKind.HourAngleWest, 0, true, 1);

        HandStatus.PadBlocked(blocked, reversed, flipped, reached).ShouldBeTrue();
        HandStatus.PadBlocked(-blocked, reversed, flipped, reached).ShouldBeFalse();
    }

    [Theory]
    [InlineData(LimitKind.Horizon)]
    [InlineData(LimitKind.Axis1)]
    [InlineData(LimitKind.Axis2)]
    public void A_limit_with_no_one_direction_is_named_and_blocks_no_button(LimitKind kind)
    {
        var reached = new LimitHeadroom(kind, 0, true);

        HandStatus.LimitReached(reached).ShouldBe(kind);
        HandStatus.PadBlocked(East, false, false, reached).ShouldBeFalse();
        HandStatus.PadBlocked(West, false, false, reached).ShouldBeFalse();
    }

    [Fact]
    public void A_limit_that_does_nothing_there_blocks_nothing_and_is_not_shown()
    {
        var silent = new LimitHeadroom(LimitKind.HourAngleWest, -1, false, 1);

        HandStatus.LimitReached(silent).ShouldBeNull();
        HandStatus.PadBlocked(West, false, false, silent).ShouldBeFalse();
        HandStatus.LimitReached(null).ShouldBeNull();
        HandStatus.PadBlocked(West, false, false, null).ShouldBeFalse();
    }

    // ---- Guiding -----------------------------------------------------------------------------------------

    [Fact]
    public void Guiding_is_active_while_any_direction_is_being_pulsed()
    {
        HandStatus.Guiding(null).ShouldBeFalse();
        HandStatus.Guiding(new GuideActivity(false, false, false, false, false)).ShouldBeFalse();
        HandStatus.Guiding(new GuideActivity(false, false, true, false, false)).ShouldBeTrue();
        HandStatus.Guiding(new GuideActivity(true, false, false, true, false)).ShouldBeTrue();
    }

    // ---- A slew that started elsewhere -------------------------------------------------------------------

    [Theory]
    [InlineData(SlewState.RaDec, true)]
    [InlineData(SlewState.AltAz, true)]
    [InlineData(SlewState.None, false)]
    [InlineData(SlewState.Settling, false)]
    [InlineData(SlewState.MoveAxis, false)]
    [InlineData(SlewState.Park, false)]
    public void A_goto_is_a_slew_that_a_phone_did_not_ask_for(SlewState slew, bool goTo)
    {
        HandStatus.IsGoTo(slew).ShouldBe(goTo);
    }

    [Fact]
    public void The_client_that_started_it_is_named_when_there_is_one_and_not_otherwise()
    {
        var named = new WatchdogLine([new WatchdogClient("PHD2", 5), new WatchdogClient("NINA", 1)], null, GoneAction.AlertOnly);

        HandStatus.Client(named).ShouldBe("NINA");
        HandStatus.Client(new WatchdogLine([new WatchdogClient(null, 2)], null, GoneAction.AlertOnly)).ShouldBeNull();
        HandStatus.Client(null).ShouldBeNull();
    }
}
