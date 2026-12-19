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

/// <summary>Angle normalisation.</summary>
public static class Angles
{
    /// <summary>Wraps an angle into [0, 360).</summary>
    public static double Normalize360(double degrees) => Wrap(degrees, 360);

    /// <summary>Wraps hours into [0, 24).</summary>
    public static double Normalize24(double hours) => Wrap(hours, 24);

    /// <summary>Degrees in [-180, 180).</summary>
    public static double Normalize180(double degrees) => Wrap(degrees + 180, 360) - 180;

    /// <summary>Wraps hours into [-12, 12), the range used for hour angles.</summary>
    public static double Normalize12(double hours) => Wrap(hours + 12, 24) - 12;


    /// <summary>Degrees to radians.</summary>
    internal static double ToRadians(double degrees) => degrees * Math.PI / 180;

    /// <summary>Radians to degrees.</summary>
    internal static double ToDegrees(double radians) => radians * 180 / Math.PI;

    private static double Wrap(double value, double period)
    {
        var result = value % period;
        if (result < 0) result += period;
        // Adding the period to a tiny negative remainder can round up to the period itself.
        return result >= period ? 0 : result;
    }
}
