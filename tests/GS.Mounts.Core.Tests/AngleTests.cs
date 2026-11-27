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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.Core.Tests;

public sealed class AngleTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(360, 0)]
    [InlineData(-1, 359)]
    [InlineData(725, 5)]
    public void Degrees_wrap_into_one_turn(double input, double expected) =>
        Angles.Normalize360(input).ShouldBe(expected, 1e-12);

    [Theory]
    [InlineData(24, 0)]
    [InlineData(-0.5, 23.5)]
    [InlineData(49, 1)]
    public void Hours_wrap_into_one_day(double input, double expected) =>
        Angles.Normalize24(input).ShouldBe(expected, 1e-12);

    [Theory]
    [InlineData(11.5, 11.5)]
    [InlineData(12, -12)]
    [InlineData(-12, -12)]
    [InlineData(13, -11)]
    public void Hour_angles_wrap_around_the_meridian(double input, double expected) =>
        Angles.Normalize12(input).ShouldBe(expected, 1e-12);

    [Fact]
    public void A_tiny_negative_angle_does_not_wrap_to_a_full_turn()
    {
        Angles.Normalize360(-1e-15).ShouldBeLessThan(360);
        Angles.Normalize24(-1e-16).ShouldBeLessThan(24);
    }
}
