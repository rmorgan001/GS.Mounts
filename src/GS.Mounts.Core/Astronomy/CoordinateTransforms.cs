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

/// <summary>Conversion between equatorial and horizontal coordinates (Meeus, chapter 13).</summary>
public static class CoordinateTransforms
{
    /// <summary>Horizontal position of an hour angle and declination.</summary>
    public static HorizontalCoordinates ToHorizontal(double hourAngleHours, double declinationDegrees, double latitudeDegrees)
    {
        var h = Angles.ToRadians(hourAngleHours * 15);
        var dec = Angles.ToRadians(declinationDegrees);
        var lat = Angles.ToRadians(latitudeDegrees);
        var east = -Math.Cos(dec) * Math.Sin(h);
        var north = Math.Sin(dec) * Math.Cos(lat) - Math.Cos(dec) * Math.Cos(h) * Math.Sin(lat);
        var up = Math.Sin(dec) * Math.Sin(lat) + Math.Cos(dec) * Math.Cos(h) * Math.Cos(lat);
        return new HorizontalCoordinates(
            Angles.Normalize360(Angles.ToDegrees(Math.Atan2(east, north))),
            Angles.ToDegrees(Math.Atan2(up, Math.Sqrt(east * east + north * north))));
    }

    /// <summary>Hour angle and declination of a horizontal position.</summary>
    public static (double HourAngleHours, double DeclinationDegrees) ToHourAngle(HorizontalCoordinates position, double latitudeDegrees)
    {
        var az = Angles.ToRadians(position.AzimuthDegrees);
        var alt = Angles.ToRadians(position.AltitudeDegrees);
        var lat = Angles.ToRadians(latitudeDegrees);
        var y = -Math.Sin(az) * Math.Cos(alt);
        var x = Math.Sin(alt) * Math.Cos(lat) - Math.Cos(alt) * Math.Cos(az) * Math.Sin(lat);
        var z = Math.Sin(alt) * Math.Sin(lat) + Math.Cos(alt) * Math.Cos(az) * Math.Cos(lat);
        return (Angles.Normalize12(Angles.ToDegrees(Math.Atan2(y, x)) / 15),
                Angles.ToDegrees(Math.Atan2(z, Math.Sqrt(x * x + y * y))));
    }
}
