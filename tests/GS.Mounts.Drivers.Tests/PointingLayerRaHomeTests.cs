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

namespace GS.Mounts.Drivers.Tests;

/// <summary>Turning the right ascension axis to its home position, for a polar scope that turns with it.</summary>
public sealed class PointingLayerRaHomeTests
{
    [Theory]
    [MemberData(nameof(PointingLayerTrackingTests.Mounts), MemberType = typeof(PointingLayerTrackingTests))]
    public async Task The_right_ascension_axis_goes_home_and_the_declination_axis_stays(AlignmentMode mode, double latitude)
    {
        if (mode == AlignmentMode.AltAz) return;
        using var h = new LayerHarness(mode, latitude);
        h.SlewTo(h.At(2, latitude > 0 ? 20 : -5));
        var before = h.Position();
        Math.Abs(h.Layer.RaOffsetFromHomeDegrees!.Value).ShouldBeGreaterThan(5);
        h.Run.Reset();

        var turning = h.Layer.RotateRaToHome();

        h.Layer.Slewing.ShouldBeTrue();
        h.Layer.SlewState.ShouldBe(SlewState.Home);
        h.Run.Set();
        await turning;
        h.WaitWhileSlewing();
        var after = h.Position();
        h.Layer.RaOffsetFromHomeDegrees!.Value.ShouldBe(0, 0.01);
        after.Axis1Degrees.ShouldBe(h.Layer.HomePosition.Axis1Degrees, 0.01);
        after.Axis2Degrees.ShouldBe(before.Axis2Degrees, 0.01);
        h.Layer.Tracking.ShouldBeFalse();
    }

    [Fact]
    public void The_offset_is_signed_and_wraps()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(2, 20));

        var offset = h.Layer.RaOffsetFromHomeDegrees!.Value;

        offset.ShouldBe(Angles.Normalize180(h.Position().Axis1Degrees - h.Layer.HomePosition.Axis1Degrees), 1e-9);
        offset.ShouldBeInRange(-180, 180);
    }

    [Fact]
    public async Task An_abort_ends_the_turn()
    {
        using var h = new LayerHarness();
        h.SlewTo(h.At(3, 20));
        h.Run.Reset();
        var turning = h.Layer.RotateRaToHome();

        await h.Interrupt(turning, h.Layer.AbortSlew);

        h.Layer.Slewing.ShouldBeFalse();
        h.Layer.LastError.ShouldBeNull();
    }

    [Fact]
    public void An_altitude_azimuth_mount_has_no_right_ascension_axis()
    {
        using var h = new LayerHarness(AlignmentMode.AltAz);

        h.Layer.RaOffsetFromHomeDegrees.ShouldBeNull();
        Should.Throw<InvalidOperationException>(() => h.Layer.RotateRaToHome());
    }
}
