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
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>The right ascension tracking offset and the extra rate a custom gearing gives, as GSServer's CalcRaRate.</summary>
public sealed class TrackingOffsetTests
{
    [Fact]
    public void An_offset_of_one_part_in_a_hundred_thousand_speeds_the_right_ascension_axis()
    {
        var rates = Tracking.Offset(new AxisRates(0.004, 0.001), 1000, 0);

        rates.Axis1DegreesPerSecond.ShouldBe(0.004 * 1.01, 1e-12);
        rates.Axis2DegreesPerSecond.ShouldBe(0.001);
    }

    [Fact]
    public void The_extra_rate_is_added_in_the_direction_the_axis_turns()
    {
        Tracking.Offset(new AxisRates(0.004, 0), 0, 0.0001).Axis1DegreesPerSecond.ShouldBe(0.0041, 1e-12);
        Tracking.Offset(new AxisRates(-0.004, 0), 0, 0.0001).Axis1DegreesPerSecond.ShouldBe(-0.0041, 1e-12);
    }

    [Fact]
    public void The_extra_rate_comes_before_the_offset_is_applied()
    {
        Tracking.Offset(new AxisRates(0.004, 0), 100000, 0.001).Axis1DegreesPerSecond.ShouldBe(0.010, 1e-12);
    }

    [Fact]
    public void A_stopped_axis_stays_stopped()
    {
        Tracking.Offset(new AxisRates(0, 0), 5000, 0.01).ShouldBe(new AxisRates(0, 0));
    }

    [Fact]
    public void Nothing_changes_nothing()
    {
        var rates = new AxisRates(0.004, -0.002);

        Tracking.Offset(rates, 0, 0).ShouldBe(rates);
    }
}