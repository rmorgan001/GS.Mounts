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

/// <summary>The largest sync: 20 to 60 degrees, 30 unless chosen, or none.</summary>
public sealed class SyncLimitTests
{
    private static SlotSettings With(double? limit) => new() { Slot = 1, SyncLimitDegrees = limit };

    [Fact]
    public void A_new_slot_has_30() => new SlotSettings { Slot = 1 }.SyncLimitDegrees.ShouldBe(30);

    [Theory]
    [InlineData(20.0)]
    [InlineData(30.0)]
    [InlineData(60.0)]
    [InlineData(null)]
    public void Accepted(double? limit) => Should.NotThrow(() => SettingsValidator.Validate(With(limit)));

    [Theory]
    [InlineData(1)]
    [InlineData(19.9)]
    [InlineData(60.1)]
    [InlineData(180)]
    public void Refused(double limit) =>
        Should.Throw<SettingsException>(() => SettingsValidator.Validate(With(limit)))
            .Message.ShouldContain("20 to 60");
}
