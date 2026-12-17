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

    [Fact]
    public void A_limit_that_has_not_been_reached_blocks_nothing()
    {
        var far = new LimitHeadroom(LimitKind.HourAngleEast, 3.5, true);

        HandStatus.LimitReached(far).ShouldBeNull();
        HandStatus.EastBlocked(far).ShouldBeFalse();
        HandStatus.WestBlocked(far).ShouldBeFalse();
    }

    [Fact]
    public void A_limit_that_is_reached_and_acts_is_named_and_blocks_its_own_direction()
    {
        var east = new LimitHeadroom(LimitKind.HourAngleEast, 0, true);
        var west = new LimitHeadroom(LimitKind.HourAngleWest, -0.2, true);

        HandStatus.LimitReached(east).ShouldBe(LimitKind.HourAngleEast);
        HandStatus.EastBlocked(east).ShouldBeTrue();
        HandStatus.WestBlocked(east).ShouldBeFalse();
        HandStatus.WestBlocked(west).ShouldBeTrue();
        HandStatus.EastBlocked(west).ShouldBeFalse();
    }

    [Theory]
    [InlineData(LimitKind.Horizon)]
    [InlineData(LimitKind.Axis1)]
    [InlineData(LimitKind.Axis2)]
    public void A_limit_with_no_one_direction_is_named_and_blocks_no_button(LimitKind kind)
    {
        var reached = new LimitHeadroom(kind, 0, true);

        HandStatus.LimitReached(reached).ShouldBe(kind);
        HandStatus.EastBlocked(reached).ShouldBeFalse();
        HandStatus.WestBlocked(reached).ShouldBeFalse();
    }

    [Fact]
    public void A_limit_that_does_nothing_there_blocks_nothing_and_is_not_shown()
    {
        var silent = new LimitHeadroom(LimitKind.HourAngleWest, -1, false);

        HandStatus.LimitReached(silent).ShouldBeNull();
        HandStatus.WestBlocked(silent).ShouldBeFalse();
        HandStatus.LimitReached(null).ShouldBeNull();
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
