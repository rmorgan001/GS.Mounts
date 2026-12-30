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

    [Theory]
    [InlineData(AlignmentMode.GermanPolar, 30)]
    [InlineData(AlignmentMode.AltAz, 30)]
    [InlineData(AlignmentMode.AltAz, 0)]     // while it takes up what the slew left
    public async Task Tracking_switched_off_as_a_slew_ends_stops_the_axes_at_once(AlignmentMode mode, int settle)
    {
        using var h = new LayerHarness(mode, Latitude);
        h.Layer.SlewSettleTime = TimeSpan.FromSeconds(settle);
        // The first wait of the length the mount spends tracking at the end of a slew.
        var wait = settle > 0 ? h.Options.AltAzInterval : TimeSpan.FromSeconds(1);
        using var reached = new ManualResetEventSlim();
        h.OnPause = delay =>
        {
            if (delay != wait || reached.IsSet) return;
            h.Run.Reset();
            reached.Set();
        };
        h.Layer.Tracking = true;
        var slew = h.Layer.SlewToCoordinatesAsync(h.At(1, 20));
        reached.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();

        h.Layer.Tracking = false;
        var before = h.Position();
        h.Clock.Advance(60);
        var after = h.Position();
        h.Run.Set();
        await slew.WaitAsync(TimeSpan.FromSeconds(30));

        // A minute of tracking is a quarter of a degree.
        after.Axis1Degrees.ShouldBe(before.Axis1Degrees, 0.001);
        after.Axis2Degrees.ShouldBe(before.Axis2Degrees, 0.001);
    }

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
            .Message.ShouldBe("The horizon limit was passed; the mount was stopped");

        h.Faults.ShouldHaveSingleItem().ShouldBe("The horizon limit was passed; the mount was stopped");
        h.Layer.Tracking.ShouldBeFalse();
        h.Layer.Slewing.ShouldBeFalse();
        h.Horizontal().AltitudeDegrees.ShouldBeGreaterThan(Lowest - 0.02);
    }
}
