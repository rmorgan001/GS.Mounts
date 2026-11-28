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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One dial.</summary>
/// <param name="Key">Its name: RaAxis, DecAxis, Az or Alt.</param>
/// <param name="Needle">Where the needle points, in degrees clockwise from the top, or null with nothing known.</param>
/// <param name="Value">The figure written on it.</param>
/// <param name="Left">What is written at its left: a resource key, or figures as they are.</param>
/// <param name="Right">The same at its right.</param>
/// <param name="Half">Only the upper half is a scale.</param>
public sealed record Gauge(string Key, double? Needle, string Value, string Left, string Right, bool Half = false);

/// <summary>GSServer's gauges: the two mount axes, and the azimuth and altitude.</summary>
public static class Gauges
{
    /// <summary>The four dials of a mount as it stands.</summary>
    /// <param name="mount">The latest state, or null.</param>
    /// <param name="mode">How the mount is built.</param>
    /// <param name="latitude">Of the site; south of the equator the axis dials are labelled the other way.</param>
    /// <param name="opticsFlipped">Turns the first axis dial half way round, for how the optics sit.</param>
    public static IReadOnlyList<Gauge> Of(MountSnapshot? mount, AlignmentMode mode, double latitude, bool opticsFlipped)
    {
        var south = latitude < 0;
        double? axis1 = mount?.Axis1.Degrees, axis2 = mount?.Axis2.Degrees;
        double? azimuth = mount?.AltAz.AzimuthDegrees, altitude = mount?.AltAz.AltitudeDegrees;
        // East of the meridian the altitude is read from the right, west of it from the left. An altazimuth mount's
        // always from the right.
        var fromLeft = mount is not null && mode != AlignmentMode.AltAz && HourAngle(mount) >= 0;
        return
        [
            // As GSServer: the top of an axis dial is 90 degrees, and its angles run anticlockwise.
            new("RaAxis", Turn(90 - axis1 + (opticsFlipped ? 180 : 0)), Written(axis1),
                south ? "East" : "West", south ? "West" : "East"),
            new("DecAxis", Turn(90 - axis2), Written(axis2), south ? "South" : "North", south ? "North" : "South"),
            new("Az", Turn(azimuth), Written(azimuth), "West", "East"),
            new("Alt", Turn(fromLeft ? 270 + altitude : 90 - altitude), Written(altitude),
                mode == AlignmentMode.AltAz ? "" : fromLeft ? "0°" : "180°",
                mode == AlignmentMode.AltAz || !fromLeft ? "0°" : "180°", Half: true)
        ];
    }

    // Hours west of the meridian, -12 to 12.
    private static double HourAngle(MountSnapshot s) =>
        Math.IEEERemainder(s.SiderealTimeHours - s.RaDec.RightAscensionHours, 24);

    private static double? Turn(double? degrees) => degrees is { } d && double.IsFinite(d)
        ? (d % 360 + 360) % 360
        : null;

    private static string Written(double? value) =>
        value is { } v && double.IsFinite(v) ? v.ToString("0.00", CultureInfo.InvariantCulture) + "°" : "--";
}
