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

namespace GS.Mounts.Core.Astronomy;

/// <summary>The two stars a polar scope is aligned with.</summary>
public enum PoleStar
{
    /// <summary>Alpha Ursae Minoris, near the north celestial pole.</summary>
    Polaris,
    /// <summary>Sigma Octantis, near the south celestial pole.</summary>
    SigmaOctantis
}

/// <summary>How the pole-star clock is read: the choices on the back of its card that change the answer.</summary>
/// <param name="Star">Which star.</param>
/// <param name="Convention">The dial's convention.</param>
/// <param name="Orientation">How the polar scope shows the sky.</param>
/// <param name="CustomRotationDegrees">Turn of the dial for the custom convention, clockwise.</param>
/// <param name="Refraction">The pole is the refracted one.</param>
public sealed record PoleClockOptions(
    PoleStarChoice Star = PoleStarChoice.Auto, ReticleConvention Convention = ReticleConvention.SkyWatcher,
    ImageOrientation Orientation = ImageOrientation.Inverted, double CustomRotationDegrees = 0, bool Refraction = false);

/// <summary>Where the pole star is now, and where it sits on the polar scope's dial.</summary>
/// <param name="Star">The star.</param>
/// <param name="RightAscensionHours">Its apparent right ascension.</param>
/// <param name="DeclinationDegrees">Its apparent declination.</param>
/// <param name="LocalApparentSiderealHours">The site's apparent sidereal time.</param>
/// <param name="HourAngleHours">The star's hour angle, 0 to 24, west of the meridian.</param>
/// <param name="PolarDistanceDegrees">How far the star is from the pole.</param>
/// <param name="SkyAngleDegrees">
/// Its direction from the pole in the sky as seen looking at it, clockwise from the top (the meridian above the
/// pole), 0 to 360.
/// </param>
/// <param name="DialAngleDegrees">Its direction on the dial under the options, clockwise from the top, 0 to 360.</param>
/// <param name="PoleRaiseDegrees">How much refraction raises the pole, 0 unless it is asked for.</param>
public sealed record PoleClockReading(
    PoleStar Star, double RightAscensionHours, double DeclinationDegrees, double LocalApparentSiderealHours,
    double HourAngleHours, double PolarDistanceDegrees, double SkyAngleDegrees, double DialAngleDegrees,
    double PoleRaiseDegrees)
{
    /// <summary>Whole minutes round a twelve-hour dial, 0 to 719.</summary>
    public int DialMinutes => (int)Math.Round(DialAngleDegrees * 2, MidpointRounding.AwayFromZero) % 720;

    /// <summary>The place as a clock reads it: "7:32", with 12 for the top.</summary>
    public string ClockText => $"{(DialMinutes / 60 is 0 ? 12 : DialMinutes / 60)}:{DialMinutes % 60:00}";

    /// <summary>The hour angle as "15h04m12s".</summary>
    public string HourAngleText
    {
        get
        {
            var seconds = (int)Math.Round(HourAngleHours * 3600, MidpointRounding.AwayFromZero) % 86400;
            return $"{seconds / 3600}h{seconds / 60 % 60:00}m{seconds % 60:00}s";
        }
    }
}

/// <summary>
/// Where the pole star sits on a polar scope's dial for a site and a time. Pure: it moves nothing and reads no clock.
/// </summary>
public static class PoleStarClock
{
    /// <summary>Polaris, J2000 (right ascension 02h31m49.09s, declination +89°15′50.8″).</summary>
    public static readonly EquatorialCoordinates PolarisJ2000 =
        new(2 + 31 / 60.0 + 49.09 / 3600, 89 + 15 / 60.0 + 50.8 / 3600);

    /// <summary>Sigma Octantis, J2000 (right ascension 21h08m46.9s, declination −88°57′23″).</summary>
    public static readonly EquatorialCoordinates SigmaOctantisJ2000 =
        new(21 + 8 / 60.0 + 46.9 / 3600, -(88 + 57 / 60.0 + 23.0 / 3600));

    /// <summary>The star to use: the one chosen, or by hemisphere for Auto.</summary>
    public static PoleStar Choose(PoleStarChoice choice, double latitudeDegrees) => choice switch
    {
        PoleStarChoice.Polaris => PoleStar.Polaris,
        PoleStarChoice.SigmaOctantis => PoleStar.SigmaOctantis,
        _ => latitudeDegrees >= 0 ? PoleStar.Polaris : PoleStar.SigmaOctantis
    };

    /// <summary>Reads the clock for a site and a UTC time, the star's apparent place coming from the transform.</summary>
    public static PoleClockReading Read(
        ICelestialTransform transform, ObservingSite site, DateTime utc, PoleClockOptions? options = null)
    {
        options ??= new PoleClockOptions();
        var star = Choose(options.Star, site.LatitudeDegrees);
        var j2000 = star == PoleStar.Polaris ? PolarisJ2000 : SigmaOctantisJ2000;
        var apparent = transform.J2000ToTopocentric(j2000, site, utc);
        var sidereal = SiderealTime.LocalApparentHours(JulianDate.FromUtc(utc), site.LongitudeDegrees);
        var hourAngle = Angles.Normalize24(sidereal - apparent.RightAscensionHours);
        var sky = SkyAngle(hourAngle, apparent.DeclinationDegrees);
        var raise = options.Refraction
            ? Refraction.FromTrueAltitude(Math.Abs(site.LatitudeDegrees), temperatureC: site.TemperatureC)
            : 0;
        return new PoleClockReading(
            star, apparent.RightAscensionHours, apparent.DeclinationDegrees, sidereal, hourAngle,
            90 - Math.Abs(apparent.DeclinationDegrees), sky,
            DialAngle(sky, options.Convention, options.Orientation, options.CustomRotationDegrees), raise);
    }

    /// <summary>
    /// The star's direction from the pole as seen looking at the pole, clockwise from the top. The star is above the
    /// pole as it crosses the meridian above it. Looking north, the star goes round the pole counterclockwise as the
    /// hour angle grows; looking south, clockwise.
    /// </summary>
    public static double SkyAngle(double hourAngleHours, double declinationDegrees) =>
        Angles.Normalize360(declinationDegrees >= 0 ? -hourAngleHours * 15 : hourAngleHours * 15);

    /// <summary>
    /// The direction on the dial. The direct sky view is the sky as it is. The Sky-Watcher dial and a custom one show
    /// it as the polar scope does: turned half way for an inverted image, flipped for a mirrored one, and the custom
    /// one then turned by the owner's rotation. PROVISIONAL: the Sky-Watcher mapping is only fixed once it has been
    /// checked against a SynScan hand controller (the release gate).
    /// </summary>
    public static double DialAngle(
        double skyAngleDegrees, ReticleConvention convention, ImageOrientation orientation, double customRotationDegrees)
    {
        if (convention == ReticleConvention.DirectSkyView) return Angles.Normalize360(skyAngleDegrees);
        var angle = orientation switch
        {
            ImageOrientation.Inverted => skyAngleDegrees + 180,
            ImageOrientation.Mirrored => -skyAngleDegrees,
            _ => skyAngleDegrees
        };
        if (convention == ReticleConvention.Custom) angle += customRotationDegrees;
        return Angles.Normalize360(angle);
    }
}
