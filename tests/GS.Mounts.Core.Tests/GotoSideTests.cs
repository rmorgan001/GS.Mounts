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

namespace GS.Mounts.Core.Tests;

/// <summary>Which side of the pier a German mount takes where a target near the meridian leaves it a choice.</summary>
public sealed class GotoSideTests
{
    [Fact]
    public void Keep_current_side_with_no_guard_chooses_as_the_version_before_did()
    {
        var recorded = SideRecord.Read();
        var index = 0;
        foreach (var @case in SideRecord.Cases())
        {
            index.ShouldBeLessThan(recorded.Length, "The record is shorter than the grid");
            var expected = recorded[index];

            Hold("SlewTarget", @case.Geometry.SlewTarget(@case.Target, @case.Current, @case.ForceFlip));
            index++;

            void Hold(string member, AxisPosition? target)
            {
                var letter = SideRecord.Letter(@case, target);
                if (letter != expected)
                    Assert.Fail($"{member}, case {index}: {letter} and not {expected} as recorded. {@case}");
            }
        }
        index.ShouldBe(recorded.Length, "The record is longer than the grid");
    }
}
