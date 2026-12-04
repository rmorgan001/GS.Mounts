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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Pointing;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Pointing a mount whose declination axis is mirrored, as a Sky-Watcher's is north of the equator.</summary>
public sealed class MirroredDeclinationLayerTests
{
    private static LayerHarness Mirrored() => new(options: o =>
        o with { Geometry = o.Geometry with { NorthernDeclinationMirrored = true } });

    [Fact]
    public void The_sky_watcher_driver_says_its_declination_is_mirrored_and_the_simulator_does_not()
    {
        new SkyWatcherDriver().Capabilities.NorthernDeclinationMirrored.ShouldBeTrue();
        new SimulatorDriver().Capabilities.NorthernDeclinationMirrored.ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_pointing_options_carry_it_to_the_geometry(bool mirrored)
    {
        var slot = new SlotSettings
        {
            Slot = 1, DriverId = "SkyWatcher", Site = new ObservingSite(51.5, 0, 0)
        };

        var options = PointingOptionsFactory.From(
            slot, AlignmentMode.GermanPolar, new MountCapabilities(), northernDeclinationMirrored: mirrored);

        options.Geometry.NorthernDeclinationMirrored.ShouldBe(mirrored);
    }

    [Fact]
    public void A_slew_ends_where_it_was_asked_to_with_the_declination_axis_mirrored()
    {
        using var h = Mirrored();
        var target = h.At(-3, 40);

        h.SlewTo(target);

        h.Faults.ShouldBeEmpty();
        h.Pointing().DeclinationDegrees.ShouldBe(40, 0.01);
        var mount = h.Position();
        var plain = new AxisGeometry(h.Options.Geometry with { NorthernDeclinationMirrored = false });
        // The same axis 1 and the other declination angle than a mount that counts as the simulator does.
        var app = h.Geometry.MountToApp(mount);
        plain.MountToApp(mount).Axis2Degrees.ShouldBe(180 - app.Axis2Degrees, 1e-6);
    }

    [Theory]
    [InlineData(GuideDirection.North, 1)]
    [InlineData(GuideDirection.South, -1)]
    public void A_declination_pulse_turns_the_axis_towards_the_direction_asked(GuideDirection direction, int north)
    {
        using var h = Mirrored();
        h.SlewTo(h.At(-3, 40));
        h.Layer.Tracking = true;
        var at = h.Position();

        h.Layer.PulseGuide(direction, 100);

        var started = h.Pulses.Started.ShouldHaveSingleItem();
        double Declination(AxisPosition p) => h.Geometry.ToEquatorial(h.Geometry.MountToApp(p), 0).DeclinationDegrees;
        var moved = Declination(at with { Axis2Degrees = at.Axis2Degrees + Math.Sign(started.Rate) * 0.1 });
        Math.Sign(moved - Declination(at)).ShouldBe(north);
    }
}
