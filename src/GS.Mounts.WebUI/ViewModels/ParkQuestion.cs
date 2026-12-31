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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Localization;
using Microsoft.Extensions.Localization;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>What is asked before a mount is parked.</summary>
public static class ParkQuestion
{
    /// <summary>
    /// The question, and how far each axis would go if the park positions were turned as the site crossed the equator
    /// and the mount has not been parked since.
    /// </summary>
    public static string Text(IStringLocalizer<Strings> text, string question, MountPanelState state) =>
        Swing(state) is var (first, second)
            ? $"{question} {text["ParkTurned", first.ToString("0"), second.ToString("0")].Value}"
            : question;

    /// <summary>The degrees each axis would go; null if there is nothing to say of it.</summary>
    public static (double Axis1, double Axis2)? Swing(MountPanelState state)
    {
        if (state.Parking is not { Turned: true } park || state.Stale || state.Snapshot is not { AtPark: false } at)
            return null;
        if ((park.Positions.FirstOrDefault(p => p.Name == park.Name)?.Position ?? state.UsualPark) is not { } to)
            return null;
        var (first, second) = (Math.Abs(to.Axis1Degrees - at.Axis1.Degrees), Math.Abs(to.Axis2Degrees - at.Axis2.Degrees));
        return first < 1 && second < 1 ? null : (first, second);
    }
}
