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
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.Core.Tests;

/// <summary>
/// The side every GoTo of a fixed grid took before the side could be chosen, one character a case, recorded from
/// commit b9d1ed0a. It is what existing users rely on, so the file is never recorded again from later code: if the grid
/// has to change, record it from that commit. The order of the cases is part of the record.
/// </summary>
internal static class SideRecord
{
    public const char Primary = 'P', Alternate = 'A', Nothing = '-';

    private static readonly (double East, double West)[] HourAngleLimits =
        [(15, 15), (0, 0), (0, 15), (15, 0), (5, 20)];

    // Degrees of hour angle: just each side of the meridian, of every limit above and of lower culmination, and
    // between.
    private static readonly double[] HourAngles =
    [
        .. new[]
        {
            0.01, 2.5, 4.99, 5.01, 14.99, 15.01, 19.99, 20.01, 45, 90, 135, 159.99, 160.01, 164.99, 165.01, 174.99,
            175.01, 179.99
        }.SelectMany(x => new[] { -x, x })
    ];

    /// <summary>One GoTo: its target's first solution, where the mount stands and whether a flip is forced.</summary>
    public sealed record Case(
        string Mount, AxisGeometry Geometry, double HourAngleDegrees, double Declination, AxisPosition Target,
        AxisPosition Current, bool ForceFlip)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Mount}, target at hour angle {HourAngleDegrees} degrees and declination {Declination}, solution " +
            $"({Target.Axis1Degrees}, {Target.Axis2Degrees}), from ({Current.Axis1Degrees}, {Current.Axis2Degrees}), " +
            $"forced flip {ForceFlip}");
    }

    /// <summary>The cases, in the order of the record.</summary>
    public static IEnumerable<Case> Cases()
    {
        foreach (var latitude in new[] { 44.0, -44.0 })
        foreach (var (east, west) in HourAngleLimits)
        foreach (var @case in German(latitude, east, west, mirrored: false))
            yield return @case;

        // As a Sky-Watcher counts its declination axis.
        foreach (var @case in German(44, 15, 15, mirrored: true)) yield return @case;

        foreach (var latitude in new[] { 44.0, -44.0 })
        {
            foreach (var upper in new[] { 190.0, 80.0 })
            foreach (var @case in Walk($"Fork at {latitude}, highest axis 2 {upper}",
                         new(new(AlignmentMode.Polar, latitude) { UpperLimitYDegrees = upper }),
                         [new(0, 40), new(-150, 130), new(150, 130), new(90, 0), new(-90, 60), new(0, 90),
                             new(200, 10)],
                         [.. HourAngles, 0, 180], [-80, 5, 80, 90]))
                yield return @case;

            // Not on the meridian itself, nor at a pole: there the last bit of a sine decides which way round the
            // azimuth comes out, and that may differ between computers.
            foreach (var @case in Walk($"Altazimuth at {latitude}", new(new(AlignmentMode.AltAz, latitude)),
                         [new(0, 0), new(170, 30), new(-170, 30), new(190, 30), new(-200, 60), new(90, 45),
                             new(-90, 45)],
                         HourAngles, [-80, 5, 80]))
                yield return @case;
        }
    }

    /// <summary>The recorded characters, in the order of <see cref="Cases"/>.</summary>
    public static string Read() => string.Concat(
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "goto-sides-b9d1ed0a.txt")).Skip(1));

    /// <summary>The character for the place a GoTo goes to.</summary>
    public static char Letter(Case @case, AxisPosition? target)
    {
        if (target is not { } mount) return Nothing;
        if (mount == @case.Target) return Primary;
        var other = @case.Geometry.Alternate(@case.Target);
        // A fork gives its second solution within half a turn of zero.
        var turns = @case.Geometry.Options.Mode == AlignmentMode.Polar && Math.Abs(mount.Axis1Degrees) <= 180
            ? Math.Round((other.Axis1Degrees - mount.Axis1Degrees) / 360)
            : 0;
        if (Math.Abs(other.Axis1Degrees - 360 * turns - mount.Axis1Degrees) < 1e-9
            && Math.Abs(other.Axis2Degrees - mount.Axis2Degrees) < 1e-9) return Alternate;
        throw new InvalidOperationException($"{mount} is neither solution: {@case}");
    }

    private static IEnumerable<Case> German(double latitude, double east, double west, bool mirrored)
    {
        var geometry = new AxisGeometry(new(AlignmentMode.GermanPolar, latitude)
        {
            HourAngleLimitEastDegrees = east, HourAngleLimitWestDegrees = west, NorthernDeclinationMirrored = mirrored
        });
        var sign = Math.Sign(latitude);
        AxisPosition[] BothSides(double hourAngle, double declination)
        {
            var normal = geometry.PrimaryFromHourAngle(hourAngle / 15, sign * declination);
            return [normal, geometry.Alternate(normal)];
        }
        AxisPosition[] standing =
        [
            .. new[] { -100, -30, -14.9, -5, -0.1, 0.1, 5, 14.9, 30, 100 }.SelectMany(x => BothSides(x, 20)),
            .. new[] { -179.0, -170, 170, 179 }.SelectMany(x => BothSides(x, 70)),
            // Home, and near the pole inside and outside the flip limits.
            new(90, 90), new(90, 89.2), new(90, 90.8), new(90, 88.9), new(90, 91.1), new(30, 90), new(150, 90.5),
            new(7.5, 90.5), new(187.5, 89.5), new(-7.5, 90.5), new(172.5, 89.5), new(0, 90), new(180, 90),
            // The park on the west side of the pier.
            geometry.PrimaryFromHourAngle(-(12 - 23.0 / 60), sign * 50)
        ];
        return Walk($"German at {latitude}, limits {east} east and {west} west{(mirrored ? ", mirrored" : "")}",
            geometry, standing, [.. HourAngles, 0, 180], [-80, 5, 80, sign * 90]);
    }

    private static IEnumerable<Case> Walk(
        string mount, AxisGeometry geometry, AxisPosition[] standing, double[] hourAngles, double[] declinations)
    {
        foreach (var current in standing)
        foreach (var hourAngle in hourAngles)
        foreach (var declination in declinations)
        foreach (var forceFlip in new[] { false, true })
            yield return new(mount, geometry, hourAngle, declination,
                geometry.PrimaryFromHourAngle(hourAngle / 15, declination), current, forceFlip);
    }
}
