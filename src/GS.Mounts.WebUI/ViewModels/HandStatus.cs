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

    /// <summary>Inside this many degrees of the nearest limit is red, as on the desktop's headroom dial.</summary>
    public const double HeadroomRed = 5;

    /// <summary>Inside this many degrees is amber; further is green.</summary>
    public const double HeadroomAmber = 15;

    /// <summary>
    /// How the nearest limit reads: "none" when it is not known, "idle" when nothing is done there, then "bad", "warn" or "ok" by
    /// the distance, as the dial's red, amber and green.
    /// </summary>
    public static string HeadroomBand(LimitHeadroom? headroom) => headroom switch
    {
        null => "none",
        { Acts: false } => "idle",
        { Degrees: <= HeadroomRed } => "bad",
        { Degrees: <= HeadroomAmber } => "warn",
        _ => "ok"
    };

    /// <summary>The distance as the dial writes it: a tenth of a degree inside ten, whole degrees beyond.</summary>
    public static string HeadroomDistance(LimitHeadroom headroom) =>
        Math.Max(0, headroom.Degrees).ToString(headroom.Degrees < 10 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + "°";

    /// <summary>
    /// Whether an East or West button of the phone's pad is greyed: the mount is at an hour angle limit that acts, and the
    /// button would turn axis 1 further past it. Which way that is comes from the mount, since it differs north and south
    /// of the equator, and from whether the button is turned round.
    /// </summary>
    /// <param name="buttonSign">The button's own sign for axis 1: +1 for W, -1 for E.</param>
    /// <param name="reversed">The button is turned round: by the page's Reverse E/W or by the sky, not both.</param>
    /// <param name="flipped">The setup's Flip E/W is on.</param>
    /// <param name="headroom">The nearest limit.</param>
    public static bool PadBlocked(int buttonSign, bool reversed, bool flipped, LimitHeadroom? headroom) =>
        LimitReached(headroom) is not null && headroom!.Axis1Into != 0
        && (reversed ^ flipped ? -buttonSign : buttonSign) == headroom.Axis1Into;

    /// <summary>Whether a button of the pad would take the mount further past a limit already passed.</summary>
    /// <param name="axis">The button's axis.</param>
    /// <param name="buttonSign">The button's own sign, as in <see cref="PadBlocked"/>.</param>
    /// <param name="reversed">The button is turned round, as in <see cref="PadBlocked"/>.</param>
    /// <param name="flipped">The setup's Flip for this axis is on.</param>
    /// <param name="past">The moves that a limit refuses.</param>
    public static bool PadPastLimit(Axis axis, int buttonSign, bool reversed, bool flipped, PastLimitMoves past) =>
        past.Has(axis, reversed ^ flipped ? -buttonSign : buttonSign);

    /// <summary>
    /// Whether a Stop is followed by the offer to turn tracking off too: only while tracking is on, which it reads as
    /// during an equatorial GoTo. A move by hand with tracking off leaves nothing to keep or turn off.
    /// </summary>
    public static bool OffersTrackingOff(MountSnapshot? snapshot) => snapshot is { Tracking: true };

    /// <summary>Whether a guider is pulsing the mount now.</summary>
    public static bool Guiding(GuideActivity? activity) => activity is { North: true } or { South: true } or { East: true } or { West: true };

    private const double SiderealDegreesPerSecond = 360.0 / 86164.0905;

    // Guide, Center and Find were 1, 16 and 128 times sidereal before they could be chosen.
    private static readonly double[] Usual = [1, 16, 128];

    /// <summary>The move rate nearest to a rate, by ratio, so that the slow rates are not lost beside the fast.</summary>
    public static double Nearest(double target, IReadOnlyList<double> rates) => rates[NearestIndex(target, rates)];

    private static int NearestIndex(double target, IReadOnlyList<double> rates)
    {
        var best = 0;
        var distance = double.MaxValue;
        for (var i = 0; i < rates.Count; i++)
        {
            var d = Math.Abs(Math.Log(Math.Max(rates[i], 1e-9) / target));
            if (d < distance)
            {
                distance = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>
    /// The rate number (1 up) a chip has when nothing has been chosen: the move rate nearest to what it was before it could
    /// be chosen, and for Slew the fastest.
    /// </summary>
    /// <param name="chip">0 Guide, 1 Center, 2 Find, 3 Slew.</param>
    /// <param name="rates">The mount's move rates.</param>
    public static int DefaultNumber(int chip, IReadOnlyList<double> rates)
    {
        if (chip >= Usual.Length) return rates.ToList().IndexOf(rates.Max()) + 1;
        return NearestIndex(Usual[chip] * SiderealDegreesPerSecond, rates) + 1;
    }

    /// <summary>
    /// What a chip moves at, in degrees a second: the move rate chosen for it in the mount's setup, or when none was chosen
    /// (or the choice is past the rates there are) the one nearest to what it was before.
    /// </summary>
    /// <param name="settings">The mount's settings.</param>
    /// <param name="chip">0 Guide, 1 Center, 2 Find, 3 Slew.</param>
    /// <param name="rates">The mount's move rates.</param>
    public static double ChipRate(SlotSettings settings, int chip, IReadOnlyList<double> rates) =>
        rates[ChipNumber(settings, chip, rates) - 1];

    /// <summary>The number (1 up) of the move rate a chip moves at, which is what its button is named.</summary>
    public static int ChipNumber(SlotSettings settings, int chip, IReadOnlyList<double> rates)
    {
        var chosen = chip switch { 0 => settings.HandGuide, 1 => settings.HandCenter, 2 => settings.HandFind, _ => settings.HandSlew };
        return chosen is { } n && n >= 1 && n <= rates.Count ? n : DefaultNumber(chip, rates);
    }

    /// <summary>A slew to coordinates: one a phone has no way to start, so someone else has.</summary>
    public static bool IsGoTo(SlewState slew) => slew is SlewState.RaDec or SlewState.AltAz;

    /// <summary>The name of the client most likely to have started it: the most recently heard from, if it gave a name.</summary>
    public static string? Client(WatchdogLine? watchdog) =>
        watchdog?.Clients.OrderBy(c => c.SecondsAgo).FirstOrDefault()?.Name;
}
