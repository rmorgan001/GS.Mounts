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

namespace GS.Mounts.Core.Tests;

/// <summary>What the messages about each limit say, word for word.</summary>
public sealed class LimitWordsTests
{
    [Theory]
    [InlineData(LimitKind.Horizon, "The horizon limit was passed; the mount was stopped")]
    [InlineData(LimitKind.HourAngleEast, "The east hour angle limit was passed; the mount was stopped")]
    [InlineData(LimitKind.HourAngleWest, "The west hour angle limit was passed; the mount was stopped")]
    [InlineData(LimitKind.Axis1, "The axis 1 limit was passed; the mount was stopped")]
    [InlineData(LimitKind.Axis2, "The axis 2 limit was passed; the mount was stopped")]
    public void A_limit_passed(LimitKind kind, string words) => LimitWords.Passed(kind).ShouldBe(words);

    [Theory]
    [InlineData(LimitKind.Horizon, "The horizon limit was reached; parking at Safe")]
    [InlineData(LimitKind.HourAngleEast, "The east hour angle limit was reached; parking at Safe")]
    [InlineData(LimitKind.HourAngleWest, "The west hour angle limit was reached; parking at Safe")]
    [InlineData(LimitKind.Axis1, "The axis 1 limit was reached; parking at Safe")]
    [InlineData(LimitKind.Axis2, "The axis 2 limit was reached; parking at Safe")]
    public void A_limit_that_parks(LimitKind kind, string words) => LimitWords.Parking(kind, "Safe").ShouldBe(words);

    [Theory]
    [InlineData(LimitKind.Horizon, "The pulse would pass the horizon limit")]
    [InlineData(LimitKind.HourAngleEast, "The pulse would pass the east hour angle limit")]
    [InlineData(LimitKind.HourAngleWest, "The pulse would pass the west hour angle limit")]
    [InlineData(LimitKind.Axis1, "The pulse would pass the axis 1 limit")]
    [InlineData(LimitKind.Axis2, "The pulse would pass the axis 2 limit")]
    public void A_pulse_refused(LimitKind kind, string words) => LimitWords.PulseRefused(kind).ShouldBe(words);

    [Theory]
    [InlineData(LimitKind.HourAngleEast, "The target is outside the east hour angle limit")]
    [InlineData(null, "The target is outside the limits of the mount")]
    public void A_target_out_of_reach(LimitKind? kind, string words) => LimitWords.Unreachable(kind).ShouldBe(words);

    [Theory]
    [InlineData(LimitKind.Axis2, "The target left the axis 2 limit")]
    [InlineData(null, "The target left the limits of the mount")]
    public void A_target_that_went_out_of_reach(LimitKind? kind, string words) =>
        LimitWords.Left(kind).ShouldBe(words);

    [Theory]
    [InlineData(PierSide.East, LimitKind.HourAngleWest, "SideOfPier: East is outside the west hour angle limit")]
    [InlineData(PierSide.West, null, "SideOfPier: West is outside the limits of the mount")]
    public void A_flip_refused(PierSide side, LimitKind? kind, string words) =>
        LimitWords.FlipRefused(side, kind).ShouldBe(words);
}
