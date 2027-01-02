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
using GS.Mounts.Core.Gym;
using GS.Mounts.Core.Pointing;
using Shouldly;

namespace GS.Mounts.Core.Tests;

/// <summary>Mounts to plan runs of Gym for, with what Setup gives them when nothing is changed.</summary>
internal static class GymWorlds
{
    public static readonly GymRange Widest = new(180, 180, 180, 180);

    /// <summary>30 degrees each way.</summary>
    public static readonly GymRange Narrow = new(30, 30, 30, 30);

    public static GymWorld Of(AlignmentMode mode, double latitude = 40, GymRange? range = null, double? lowest = null,
        AxisPosition? home = null)
    {
        var geometry = new GeometryOptions(mode, latitude)
        {
            HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15
        };
        if (mode == AlignmentMode.Polar)
            geometry = geometry with { AxisLimitXDegrees = 115, LowerLimitYDegrees = -90, UpperLimitYDegrees = 90 };
        var at = home ?? DefaultPositions.Home(new AxisGeometry(geometry));
        var limits = GymLimits.From(new PointingOptions
        {
            Geometry = geometry, Site = new ObservingSite(latitude, 0, 0), HomePosition = at, ParkPosition = at,
            MinimumAltitudeDegrees = lowest
        });
        return new GymWorld(limits, range ?? Narrow, new GymArea(), new GearMap(), limits.Origin()!.Value,
            GymSpeeds.Measured(4, 4));
    }

    /// <summary>The world after a cable check of it has been made.</summary>
    public static GymWorld Checked(this GymWorld world)
    {
        var area = world.Cleared.Copy();
        foreach (var (from, move) in Steps(GymPlanner.Plan(new(GymTest.CableCheck), world, world.Origin).Moves, world.Origin))
            area.Visited(world.Offset(from), world.Offset(move.To));
        return world with { Cleared = area };
    }

    public static AxisPosition Offset(this GymWorld world, AxisPosition at) =>
        new(at.Axis1Degrees - world.Origin.Axis1Degrees, at.Axis2Degrees - world.Origin.Axis2Degrees);

    public static AxisPosition At(this GymWorld world, double axis1, double axis2) =>
        new(world.Origin.Axis1Degrees + axis1, world.Origin.Axis2Degrees + axis2);

    /// <summary>Each move with where it begins.</summary>
    public static IEnumerable<(AxisPosition From, GymMove Move)> Steps(IEnumerable<GymMove> moves, AxisPosition from)
    {
        foreach (var move in moves)
        {
            yield return (from, move);
            from = move.To;
        }
    }

    /// <summary>How far a move turns the axis that turns further.</summary>
    public static double Turn(AxisPosition from, AxisPosition to) => Math.Max(
        Math.Abs(to.Axis1Degrees - from.Axis1Degrees), Math.Abs(to.Axis2Degrees - from.Axis2Degrees));
}
