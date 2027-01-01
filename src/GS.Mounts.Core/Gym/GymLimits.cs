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
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Core.Gym;

/// <summary>A copy of the limits in force, which does not change when they do.</summary>
public sealed class GymLimits
{
    /// <summary>The fewest degrees that must be left to every limit.</summary>
    public const double ToSpare = 1;

    /// <summary>
    /// An axis sent to an angle stops a step or two short of it or beyond, which must not count against the next move.
    /// </summary>
    internal const double Tolerance = 0.01;

    // How far from home a place to start is looked for.
    private const int OriginReach = 30;

    private readonly AxisGeometry _geometry;
    private readonly double? _lowest;

    private GymLimits(PointingOptions options)
    {
        // One of its own: the layer's is changed under it when a setting is.
        _geometry = new AxisGeometry(options.Geometry);
        _lowest = options.MinimumAltitudeDegrees;
        Home = options.HomePosition;
    }

    /// <summary>The home position the limits were taken with, in mount angles.</summary>
    public AxisPosition Home { get; }

    /// <summary>The mount is a German one, with a counterweight bar.</summary>
    internal bool IsGerman => _geometry.Options.Mode == AlignmentMode.GermanPolar;

    /// <summary>Takes the limits out of the options in force.</summary>
    public static GymLimits From(PointingOptions options) => new(options);

    /// <summary>The fewest degrees left to any limit, less than nought past one; null if there is none.</summary>
    public double? Margin(AxisPosition at) => LimitExcess.Margin(_geometry, at, _lowest, tracking: false);

    /// <summary>
    /// Where a run starts and its range is counted from: home, or the nearest place to it, by whole degrees and no
    /// further than 30, with enough to spare. Null if there is none.
    /// </summary>
    public AxisPosition? Origin()
    {
        var places = from axis1 in Enumerable.Range(-OriginReach, 2 * OriginReach + 1)
            from axis2 in Enumerable.Range(-OriginReach, 2 * OriginReach + 1)
            let squared = axis1 * axis1 + axis2 * axis2
            where squared <= OriginReach * OriginReach
            // Of places equally near, the one that turns axis 1 least, and so always the same one.
            orderby squared, Math.Abs(axis1), axis1, axis2
            select new AxisPosition(Home.Axis1Degrees + axis1, Home.Axis2Degrees + axis2);
        foreach (var place in places)
        {
            if (Margin(place) is not { } margin || margin >= ToSpare - Tolerance) return place;
        }
        return null;
    }

    /// <summary>The limits <see cref="Spares"/> measures, in its order. Each end of an axis's travel is one.</summary>
    internal static readonly LimitKind[] Kinds =
    [
        LimitKind.Horizon, LimitKind.HourAngleEast, LimitKind.HourAngleWest,
        LimitKind.Axis1, LimitKind.Axis1, LimitKind.Axis2, LimitKind.Axis2
    ];

    /// <summary>
    /// The degrees left to each limit, infinite for one that does not apply. The least of them is <see cref="Margin"/>;
    /// apart, they show a move that leaves one limit and comes to another.
    /// </summary>
    internal void Spares(AxisPosition at, Span<double> into)
    {
        into[..Kinds.Length].Fill(double.PositiveInfinity);
        if (_lowest is not null) into[0] = -LimitExcess.PastBy(_geometry, at, LimitKind.Horizon, _lowest);
        var options = _geometry.Options;
        if (options.Mode == AlignmentMode.GermanPolar)
        {
            (into[1], into[2]) = _geometry.HourAngleHeadroom(at.Axis1Degrees);
            return;
        }
        into[3] = at.Axis1Degrees + options.AxisLimitXDegrees;
        into[4] = options.AxisLimitXDegrees - at.Axis1Degrees;
        into[5] = at.Axis2Degrees - options.LowerLimitYDegrees;
        into[6] = options.UpperLimitYDegrees - at.Axis2Degrees;
    }
}
