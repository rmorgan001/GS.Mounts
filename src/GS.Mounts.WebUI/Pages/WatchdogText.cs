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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Localization;
using Microsoft.Extensions.Localization;

namespace GS.Mounts.WebUI.Pages;

/// <summary>What the watchdog says of itself, the same on every page that says it.</summary>
public static class WatchdogText
{
    /// <summary>Armed: it will act if nothing comes, it is counting down to it, or it is acting now.</summary>
    public static bool IsArmed(WatchdogLine? watching) =>
        watching is { } line
        && (line.ActingInSeconds is not null || line.State is WatchdogState.Armed or WatchdogState.Acting);

    /// <summary>The line for what it is doing now.</summary>
    public static string Of(IStringLocalizer<Strings> text, WatchdogLine watching) => watching switch
    {
        { ActingInSeconds: { } left } => text["WatchdogActing" + watching.Action, $"{left / 60}:{left % 60:00}"],
        { State: WatchdogState.Armed, ActsAt: { } at } =>
            text["WatchdogArmedAt" + watching.Action, at.ToString("t", CultureInfo.CurrentCulture)],
        { State: WatchdogState.Armed } => text["WatchdogStateArmed" + watching.Action, watching.Minutes],
        { State: WatchdogState.Acting } => text["WatchdogStateActing" + watching.Action],
        { State: WatchdogState.Held } => text["WatchdogStateHeld" + watching.Hold],
        _ => text["WatchdogState" + watching.State, watching.Minutes]
    };
}
