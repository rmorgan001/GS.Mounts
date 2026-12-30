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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>How the pages write a park position. Default is called by its name in every language.</summary>
public static class ParkText
{
    /// <summary>
    /// A position as a list offers it: a saved one by its name, and Default, which nobody typed in, with its degrees
    /// where they are known.
    /// </summary>
    public static string Label(ParkChoice choice) =>
        DefaultPark.Is(choice.Name) && choice.Position is { } at ? $"{choice.Name} ({Angles(at)})" : choice.Name;

    /// <summary>Both axis angles.</summary>
    public static string Angles(AxisPosition at) => $"{Degrees(at.Axis1Degrees)} / {Degrees(at.Axis2Degrees)}";

    /// <summary>An axis angle, in the page's language.</summary>
    public static string Degrees(double value) => value.ToString("0.##", CultureInfo.CurrentCulture) + "°";
}
