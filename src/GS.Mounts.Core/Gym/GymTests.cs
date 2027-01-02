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

namespace GS.Mounts.Core.Gym;

/// <summary>A way to sweep an axis.</summary>
public enum GymWay
{
    /// <summary>In short hops, each ending by itself.</summary>
    Gentle,
    /// <summary>In one move, at the mount's own speed.</summary>
    Fast,
    /// <summary>At a chosen rate.</summary>
    Steady
}

/// <summary>The tests, numbered as in the design.</summary>
public enum GymTest
{
    /// <summary>The cable check, which every other test needs.</summary>
    CableCheck = 1,
    /// <summary>The mark at home.</summary>
    HomeMark = 2,
    /// <summary>A full sweep of axis 1.</summary>
    Axis1Sweep = 3,
    /// <summary>A full sweep of axis 2.</summary>
    Axis2Sweep = 4,
    /// <summary>Both axes at once.</summary>
    BothSweep = 5,
    /// <summary>The parts of the gears used least.</summary>
    FillGaps = 6,
    /// <summary>A slow, unbroken movement to listen to.</summary>
    SlowCrawl = 7,
    /// <summary>A part of an axis, over and over.</summary>
    OneSection = 8,
    /// <summary>Whole turns of the worm at several places.</summary>
    WormTurns = 9,
    /// <summary>Each of the mount's own speeds, both ways.</summary>
    SpeedLadder = 10,
    /// <summary>Short moves to and fro.</summary>
    Reversals = 11,
    /// <summary>Short moves at a steady speed, one after another.</summary>
    StartsAndStops = 12,
    /// <summary>How far an axis goes on once it is told to stop.</summary>
    StoppingDistance = 13,
    /// <summary>A long run at one speed.</summary>
    Endurance = 14,
    /// <summary>With the counterweight bar out to the side, where the motors lift the most.</summary>
    HeavyLoad = 15,
    /// <summary>Tracking, measured.</summary>
    Tracking = 16,
    /// <summary>Guide pulses each way.</summary>
    GuidePulses = 17,
    /// <summary>GoTos across the gear used least.</summary>
    GapGotos = 18,
    /// <summary>The same target from both directions.</summary>
    BothWaysGoto = 19,
    /// <summary>A pattern of points in the sky.</summary>
    StarPattern = 20
}

/// <summary>A test with the values chosen for it.</summary>
/// <param name="Test">Which.</param>
/// <param name="Way">How it sweeps.</param>
/// <param name="Passes">How many times.</param>
/// <param name="TargetPercent">How much of the gear in reach is to be used, for <see cref="GymTest.FillGaps"/>.</param>
/// <param name="Values">What else is chosen for it; null for the usual.</param>
public sealed record GymChoice(
    GymTest Test, GymWay Way = GymWay.Gentle, int Passes = 1, int TargetPercent = 90, GymValues? Values = null);

/// <summary>What a test lets the user choose.</summary>
[Flags]
public enum GymValueKinds
{
    /// <summary>Nothing.</summary>
    None = 0,
    /// <summary>The axis.</summary>
    Axis = 1,
    /// <summary>The section.</summary>
    Section = 2,
    /// <summary>The speed.</summary>
    Speed = 4,
    /// <summary>How many times.</summary>
    Count = 8,
    /// <summary>How long.</summary>
    Minutes = 16,
    /// <summary>The teeth of the worm wheel, for a mount that does not know them.</summary>
    Teeth = 32
}

/// <summary>What can be chosen for a test. Each test uses those of <see cref="Used"/>.</summary>
public sealed record GymValues
{
    /// <summary>The axis; null for both, one after the other.</summary>
    public Axis? Axis { get; init; }

    /// <summary>Where the section begins, in degrees from the origin.</summary>
    public int From { get; init; } = -15;

    /// <summary>Where it ends.</summary>
    public int To { get; init; } = 15;

    /// <summary>How fast, in degrees a second.</summary>
    public double Speed { get; init; } = 0.25;

    /// <summary>How many times.</summary>
    public int Count { get; init; } = 10;

    /// <summary>For how long.</summary>
    public int Minutes { get; init; } = 10;

    /// <summary>The teeth of the worm wheel, if the mount does not say how long a turn of its worm is.</summary>
    public int? WormTeeth { get; init; }

    /// <summary>The usual values of a test.</summary>
    /// <param name="test">Which.</param>
    public static GymValues For(GymTest test) => test switch
    {
        GymTest.OneSection => new GymValues { Count = 5 },
        GymTest.HeavyLoad => new GymValues { Count = 3 },
        GymTest.Endurance => new GymValues { Speed = 1 },
        _ => new GymValues()
    };

    /// <summary>What a test lets the user choose.</summary>
    /// <param name="test">Which.</param>
    public static GymValueKinds Used(GymTest test) => test switch
    {
        GymTest.SlowCrawl => GymValueKinds.Axis | GymValueKinds.Section | GymValueKinds.Speed,
        GymTest.OneSection => GymValueKinds.Axis | GymValueKinds.Section | GymValueKinds.Count,
        GymTest.WormTurns => GymValueKinds.Axis | GymValueKinds.Teeth,
        GymTest.SpeedLadder or GymTest.StoppingDistance => GymValueKinds.Axis,
        GymTest.Reversals or GymTest.StartsAndStops => GymValueKinds.Axis | GymValueKinds.Count,
        GymTest.Endurance => GymValueKinds.Axis | GymValueKinds.Speed | GymValueKinds.Minutes,
        GymTest.HeavyLoad => GymValueKinds.Count,
        _ => GymValueKinds.None
    };

    /// <summary>The same, with each number brought within what makes sense. Whether a section fits is the planner's to say.</summary>
    public GymValues Sane() => this with
    {
        From = Math.Clamp(From, -GymRange.Widest, GymRange.Widest), To = Math.Clamp(To, -GymRange.Widest, GymRange.Widest),
        Speed = double.IsFinite(Speed) ? Math.Clamp(Speed, 0.05, 20) : 0.25, Count = Math.Clamp(Count, 1, 50),
        Minutes = Math.Clamp(Minutes, 1, 120), WormTeeth = WormTeeth is { } teeth ? Math.Clamp(teeth, 30, 1500) : null
    };
}

/// <summary>A reason to show: a text of the resources and what goes into it.</summary>
/// <param name="Key">The name of the text.</param>
/// <param name="Figures">What goes into it.</param>
public sealed record GymReason(string Key, params object[] Figures);
