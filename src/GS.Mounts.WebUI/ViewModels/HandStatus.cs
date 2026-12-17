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
using GS.Mounts.Core.Domain;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>What the hand control page says about limits, guiding and slews that were started by someone else.</summary>
public static class HandStatus
{
    /// <summary>The limit the mount is at, when it is at one that stops it; null otherwise.</summary>
    public static LimitKind? LimitReached(LimitHeadroom? headroom) =>
        headroom is { Acts: true, Degrees: <= 0 } ? headroom.Kind : null;

    /// <summary>Whether the East button is blocked: the mount is at its east hour-angle limit.</summary>
    public static bool EastBlocked(LimitHeadroom? headroom) => LimitReached(headroom) == LimitKind.HourAngleEast;

    /// <summary>Whether the West button is blocked: the mount is at its west hour-angle limit.</summary>
    public static bool WestBlocked(LimitHeadroom? headroom) => LimitReached(headroom) == LimitKind.HourAngleWest;

    /// <summary>Whether a guider is pulsing the mount now.</summary>
    public static bool Guiding(GuideActivity? activity) => activity is { North: true } or { South: true } or { East: true } or { West: true };

    private const double SiderealDegreesPerSecond = 360.0 / 86164.0905;

    /// <summary>
    /// What a chip moves at, in degrees a second: the mount's own setting for it, kept to the slowest and fastest rates
    /// the mount has. The fourth chip is the mount's fastest unless a rate is set for it.
    /// </summary>
    /// <param name="settings">The mount's settings.</param>
    /// <param name="chip">0 Guide, 1 Center, 2 Find, 3 Slew.</param>
    /// <param name="mountRates">The rates the mount moves at.</param>
    public static double ChipRate(SlotSettings settings, int chip, IReadOnlyList<double> mountRates)
    {
        var fastest = mountRates.Max();
        var slowest = mountRates.Min();
        var multiple = chip switch
        {
            0 => settings.HandGuideRate,
            1 => settings.HandCenterRate,
            2 => settings.HandFindRate,
            _ => settings.HandSlewRate
        };
        return multiple == 0 ? fastest : Math.Clamp(multiple * SiderealDegreesPerSecond, slowest, fastest);
    }

    /// <summary>A slew to coordinates: one a phone has no way to start, so someone else has.</summary>
    public static bool IsGoTo(SlewState slew) => slew is SlewState.RaDec or SlewState.AltAz;

    /// <summary>The name of the client most likely to have started it: the most recently heard from, if it gave a name.</summary>
    public static string? Client(WatchdogLine? watchdog) =>
        watchdog?.Clients.OrderBy(c => c.SecondsAgo).FirstOrDefault()?.Name;
}
