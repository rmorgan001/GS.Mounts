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
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>One coordinate in the bar.</summary>
public sealed record CoordinateItem(string Label, string Value, bool IsRa = false);

/// <summary>One part of the mount's state.</summary>
/// <param name="Key">Names its text.</param>
/// <param name="On">It is so now.</param>
/// <param name="Busy">It marks the mount as occupied, and is lit to say so.</param>
public sealed record StateFlag(string Key, bool On, bool Busy = false);

/// <summary>
/// The coordinates and state beside a mount's name, in the forms of GS Point3D Web, whatever the language.
/// </summary>
public sealed class CoordinateBarViewModel
{
    private const string None = "--";

    /// <summary>Right ascension shows in degrees, not hours.</summary>
    public bool RaInDegrees { get; set; }

    public void ToggleRa() => RaInDegrees = !RaInDegrees;

    public IReadOnlyList<CoordinateItem> Coordinates(MountSnapshot? s)
    {
        string Ra(double hours) => RaInDegrees
            ? Sexagesimal(hours * 15, "\u00b0 ", 2, wrapAt: 360)
            : Sexagesimal(hours, "h ", 2, wrapAt: 24);

        double? hourAngle = s is null ? null : Angles.Normalize12(s.SiderealTimeHours - s.RaDec.RightAscensionHours);
        return
        [
            new("Ra", s is null ? None : Ra(s.RaDec.RightAscensionHours), IsRa: true),
            new("Dec", s is null ? None : Sexagesimal(s.RaDec.DeclinationDegrees, "\u00b0 ", 2)),
            new("Az", s is null ? None : Sexagesimal(s.AltAz.AzimuthDegrees, "\u00b0 ", 2, wrapAt: 360)),
            new("Alt", s is null ? None : Sexagesimal(s.AltAz.AltitudeDegrees, "\u00b0 ", 2)),
            new("Lha", hourAngle is { } lha ? Sexagesimal(lha, ":", 0) : None),
            new("Lst", s is null ? None : Sexagesimal(s.SiderealTimeHours, "h ", 2, wrapAt: 24))
        ];
    }

    public static IReadOnlyList<StateFlag> Flags(MountSnapshot? s) => s is null
        ? []
        :
        [
            new("Tracking", s.Tracking),
            new("Slewing", s.Slew != SlewState.None, Busy: true),
            new("Parked", s.AtPark, Busy: true),
            new("AtHome", s.AtHome),
            new("Guiding", s.IsPulseGuidingRa || s.IsPulseGuidingDec)
        ];

    // Rounded to what is shown first, so that seconds never show as 60.
    private static string Sexagesimal(double value, string unit, int places, double wrapAt = 0)
    {
        if (!double.IsFinite(value)) return None;
        var scale = Math.Pow(10, places);
        var total = Math.Round(Math.Abs(value) * 3600 * scale) / scale;
        // A figure that rounds up to the full circle is its start.
        if (wrapAt > 0 && total >= wrapAt * 3600) total -= wrapAt * 3600;
        var whole = (long)(total / 3600);
        total -= whole * 3600;
        var minutes = (long)(total / 60);
        var seconds = total - minutes * 60;
        var format = places > 0 ? "00." + new string('0', places) : "00";
        var sign = value < 0 && (whole > 0 || minutes > 0 || seconds > 0) ? "-" : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"{sign}{whole:00}{unit}{minutes:00}:{seconds.ToString(format, CultureInfo.InvariantCulture)}");
    }
}
