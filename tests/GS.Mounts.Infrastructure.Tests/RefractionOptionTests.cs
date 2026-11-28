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
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Astrometry;
using GS.Mounts.Infrastructure.Pointing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>Refraction in the J2000 conversions, and the settings that reach the pointing layer.</summary>
public sealed class RefractionOptionTests
{
    private static readonly DateTime Date = new(2028, 11, 13, 4, 33, 36, DateTimeKind.Utc);
    private static readonly ObservingSite Warm = new(51.5, 0, 50, 20);

    // A place about ten degrees up from Greenwich at that moment is lifted by some five arc minutes.
    private static EquatorialCoordinates Low(ICelestialTransform transform)
    {
        var sidereal = SiderealTime.LocalApparentHours(JulianDate.FromUtc(Date), 0);
        return transform.TopocentricToJ2000(new(sidereal, -28.5), Warm, Date);
    }

    [Fact]
    public void Refraction_lifts_a_low_object_and_cold_air_lifts_it_more()
    {
        ICelestialTransform transform = new AscomCelestialTransform();
        var star = Low(transform);

        var bare = transform.J2000ToTopocentric(star, Warm, Date);
        var seen = transform.J2000ToTopocentric(star, Warm, Date, refraction: true);
        var cold = transform.J2000ToTopocentric(star, Warm with { TemperatureC = -20 }, Date, refraction: true);

        // On the meridian, south: higher means a greater declination.
        var lift = (seen.DeclinationDegrees - bare.DeclinationDegrees) * 60;
        lift.ShouldBeInRange(3, 8);
        ((cold.DeclinationDegrees - bare.DeclinationDegrees) * 60).ShouldBeGreaterThan(lift * 1.1);
    }

    [Fact]
    public void Converting_back_with_refraction_returns_the_place()
    {
        ICelestialTransform transform = new AscomCelestialTransform();
        var star = Low(transform);

        var back = transform.TopocentricToJ2000(
            transform.J2000ToTopocentric(star, Warm, Date, refraction: true), Warm, Date, refraction: true);

        back.DeclinationDegrees.ShouldBe(star.DeclinationDegrees, 2.0 / 3600);
    }

    [Fact]
    public void The_slots_settings_reach_the_pointing_layer()
    {
        var slot = new SlotSettings
        {
            Slot = 1, DriverId = "Simulator", Site = new ObservingSite(51.5, 0, 0, -3),
            BaseRates = new BaseTrackingRates(Solar: 15.1)
        };

        var options = PointingOptionsFactory.From(slot, AlignmentMode.GermanPolar, new MountCapabilities());

        options.Refraction.ShouldBeTrue();
        options.BaseRates.Solar.ShouldBe(15.1);
        options.Site.TemperatureC.ShouldBe(-3);
    }
}
