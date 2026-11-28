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
using System.Globalization;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>A slew that misses leaves a working mount, but must be known to have failed.</summary>
public sealed class SlewMissedTests
{
    [Fact]
    public async Task A_slew_that_misses_says_so_before_it_stops_counting_as_slewing()
    {
        using var h = new LayerHarness();
        var slewing = new List<bool>();
        h.Layer.SlewFailed += (_, _) => slewing.Add(h.Layer.Slewing);
        // Axis 2 always ends half a degree beyond where it was sent.
        h.Link.Alter = command => command.StartsWith("gototarget|2|")
            ? "gototarget|2|" + (double.Parse(command[13..], CultureInfo.InvariantCulture) + 0.5)
                .ToString(CultureInfo.InvariantCulture)
            : command;
        h.Layer.Tracking = true;

        await Should.ThrowAsync<SlewException>(() => h.Layer.SlewToCoordinatesAsync(h.At(1, 20)));

        slewing.ShouldBe([true]);
        h.Faults.ShouldBeEmpty();
    }
}
