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
using GS.Mounts.Core.Gym;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>One main gear of a map.</summary>
/// <param name="Times">How often each of its 360 degrees was used.</param>
/// <param name="InReach">Which of them the limits and the range leave; null with no mount connected.</param>
public sealed record GymGear(IReadOnlyList<int> Times, IReadOnlyList<bool>? InReach);

/// <summary>The gear map as a page shows it.</summary>
/// <param name="Axis1">The gear of axis 1.</param>
/// <param name="Axis2">The gear of axis 2.</param>
/// <param name="Marks">The spots marked, oldest first.</param>
/// <param name="Doubt">Why it may no longer line up.</param>
public sealed record GymMapView(GymGear Axis1, GymGear Axis2, IReadOnlyList<GymMark> Marks, GymMapDoubt Doubt)
{
    /// <summary>A map with nothing on it.</summary>
    public static GymMapView Empty { get; } = new(new(new int[GearMap.Parts], null), new(new int[GearMap.Parts], null), [],
        GymMapDoubt.None);
}

/// <summary>Where the axes were at a moment of a run, and how fast.</summary>
/// <param name="Seconds">Since the run started.</param>
/// <param name="Axis1Degrees">The mount angle of axis 1.</param>
/// <param name="Axis2Degrees">The mount angle of axis 2.</param>
/// <param name="Axis1Speed">Its speed in degrees a second, without its direction.</param>
/// <param name="Axis2Speed">The same of axis 2.</param>
public sealed record GymSample(
    double Seconds, double Axis1Degrees, double Axis2Degrees, double Axis1Speed, double Axis2Speed);

/// <summary>A run that is over, as it was kept.</summary>
/// <param name="StartedUtc">When it started.</param>
/// <param name="EndedUtc">When it ended.</param>
/// <param name="End">How.</param>
/// <param name="Tests">What came of each test, in order.</param>
public sealed record GymPastRun(DateTime StartedUtc, DateTime EndedUtc, GymEnd End, IReadOnlyList<GymTestRecord> Tests);
