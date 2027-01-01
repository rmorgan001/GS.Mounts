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
public sealed record GymChoice(GymTest Test, GymWay Way = GymWay.Gentle, int Passes = 1, int TargetPercent = 90);

/// <summary>A reason to show: a text of the resources and what goes into it.</summary>
/// <param name="Key">The name of the text.</param>
/// <param name="Figures">What goes into it.</param>
public sealed record GymReason(string Key, params object[] Figures);
