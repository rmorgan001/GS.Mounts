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
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>How far beyond its rate an axis may be found before a position read is taken to be wrong.</summary>
public sealed class PositionJumpAllowanceTests
{
    private static SlotSettings With(double degrees) => new() { Slot = 1, PositionJumpAllowanceDegrees = degrees };

    [Fact]
    public void A_new_slot_allows_half_a_degree() =>
        new SlotSettings { Slot = 1 }.PositionJumpAllowanceDegrees.ShouldBe(0.5);

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.5)]
    [InlineData(10)]
    public void Accepted(double degrees) => Should.NotThrow(() => SettingsValidator.Validate(With(degrees)));

    [Theory]
    [InlineData(0)]
    [InlineData(0.05)]
    [InlineData(10.5)]
    [InlineData(double.NaN)]
    public void Refused(double degrees) =>
        Should.Throw<SettingsException>(() => SettingsValidator.Validate(With(degrees)));
}
