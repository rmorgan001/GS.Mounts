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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>The settle time is part of a slew, but the mount tracks through it, and limits hold.</summary>
public sealed class SettleLimitTests
{
    private const double Latitude = 51.5;
    private const double Lowest = 20;

    [Fact]
    public void Tracking_past_a_limit_while_settling_stops_the_mount()
    {
        using var h = new LayerHarness(AlignmentMode.Polar, Latitude,
            slot: s => s with { Limits = new LimitSettings(Lowest, 15, 15) });
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(100);
        // Setting in the west, about a minute of sky above the limit.
        var hourAngle = 0.0;
        while (CoordinateTransforms.ToHorizontal(hourAngle, 0, Latitude).AltitudeDegrees > Lowest + 0.15)
            hourAngle += 0.0001;
        h.Layer.Tracking = true;

        // A caller waiting for the slew is told why it failed.
        Should.Throw<InvalidOperationException>(() => h.Layer.SlewToCoordinates(h.At(hourAngle, 0)))
            .Message.ShouldContain("horizon");

        h.Faults.ShouldHaveSingleItem().ShouldContain("horizon");
        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
        h.Horizontal().AltitudeDegrees.ShouldBeGreaterThan(Lowest - 0.02);
    }
}
