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
using GS.Mounts.Core.Gym;
using GS.Mounts.Localization;
using Microsoft.Extensions.Localization;

namespace GS.Mounts.WebUI.Pages;

/// <summary>Gym in words.</summary>
internal static class GymText
{
    /// <summary>A reason, with its figures.</summary>
    public static string Of(IStringLocalizer<Strings> text, GymReason reason) => text[reason.Key, reason.Figures];

    /// <summary>What an axis is called on this type of mount.</summary>
    public static string AxisName(IStringLocalizer<Strings> text, Axis axis, AlignmentMode? mode) => mode == AlignmentMode.AltAz
        ? text[axis == Axis.Axis1 ? "Azimuth" : "Altitude"]
        : text[axis == Axis.Axis1 ? "RightAscension" : "Declination"];

    /// <summary>A test's name.</summary>
    public static string Test(IStringLocalizer<Strings> text, GymTest test, AlignmentMode? mode) => test switch
    {
        GymTest.Axis1Sweep => text["GymTestSweep", AxisName(text, Axis.Axis1, mode)],
        GymTest.Axis2Sweep => text["GymTestSweep", AxisName(text, Axis.Axis2, mode)],
        _ => text["GymTest" + test]
    };

    /// <summary>A time as hours, minutes and seconds, or minutes and seconds.</summary>
    public static string Time(TimeSpan time) =>
        time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
