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
using ASCOM.Tools;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.Infrastructure.Astrometry;

/// <summary><see cref="ICelestialTransform"/> using the ASCOM library's SOFA-based transform.</summary>
public sealed class AscomCelestialTransform : ICelestialTransform
{
    // The library takes no site lower than this. A few places are, and so little height changes no result here.
    private const double LowestElevation = -300;

    // The library does not promise thread safety, and conversions are rare, so they take turns.
    private readonly Lock _gate = new();

    /// <inheritdoc />
    public EquatorialCoordinates J2000ToTopocentric(
        EquatorialCoordinates j2000, ObservingSite site, DateTime utc, bool refraction = false) =>
        Convert(site, utc, refraction,
            t => t.SetJ2000(j2000.RightAscensionHours, j2000.DeclinationDegrees),
            t => new EquatorialCoordinates(t.RATopocentric, t.DECTopocentric));

    /// <inheritdoc />
    public EquatorialCoordinates TopocentricToJ2000(
        EquatorialCoordinates topocentric, ObservingSite site, DateTime utc, bool refraction = false) =>
        Convert(site, utc, refraction,
            t => t.SetTopocentric(topocentric.RightAscensionHours, topocentric.DeclinationDegrees),
            t => new EquatorialCoordinates(t.RAJ2000, t.DecJ2000));

    private EquatorialCoordinates Convert(
        ObservingSite site, DateTime utc, bool refraction, Action<Transform> set,
        Func<Transform, EquatorialCoordinates> get)
    {
        var julianDate = JulianDate.FromUtc(utc);
        lock (_gate)
        {
            using var transform = new Transform
            {
                SiteLatitude = site.LatitudeDegrees,
                SiteLongitude = site.LongitudeDegrees,
                SiteElevation = Math.Max(site.ElevationMetres, LowestElevation),
                SiteTemperature = site.TemperatureC,
                Refraction = refraction,
                JulianDateUTC = julianDate
            };
            set(transform);
            return get(transform);
        }
    }
}
