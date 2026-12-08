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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using static GS.Mounts.Infrastructure.Import.GsServerSettingsMap;

namespace GS.Mounts.Infrastructure.Import;

/// <summary>
/// What of one mount's settings another may take, in the groups GSServer's import uses: the items that copy them,
/// and the fields that show the change.
/// </summary>
internal static class MountSettingsMap
{
    // The driver's own record of its settings' version, and the kind of mount, neither of which is copied.
    private static readonly string[] Kept = ["version", "mountType"];

    /// <param name="from">The mount copied from, its site as values.</param>
    /// <param name="sameDriver">Both mounts use the same driver, so that its options mean the same.</param>
    public static IReadOnlyList<ImportItem> From(SlotSettings from, bool sameDriver)
    {
        var items = new List<ImportItem?>
        {
            Site(from), Park(from), AutoHome(from), GuideRates(from), GuidePulses(from), MoveRates(from),
            Connection(from), Limits(from), SyncLimit(from), PositionJumpAllowance(from), AxisTravel(from), LimitActions(from)
        };
        if (sameDriver) items.Add(Driver(from));
        return [.. items.OfType<ImportItem>()];
    }

    private static ImportItem? Site(SlotSettings from)
    {
        if (from.Site?.Custom is not { } place) return null;
        return new ImportItem(ImportGroup.Site,
            slot => slot with
            {
                Site = new ObservingSite(place.LatitudeDeg, place.LongitudeDeg, place.ElevationM, place.TemperatureC)
            },
            [
                ("Latitude", s => Show(s.Site?.Custom?.LatitudeDeg)),
                ("Longitude", s => Show(s.Site?.Custom?.LongitudeDeg)),
                ("Elevation", s => Show(s.Site?.Custom?.ElevationM)),
                ("Temperature", s => Show(s.Site?.Custom?.TemperatureC))
            ]);
    }

    private static ImportItem? Park(SlotSettings from)
    {
        var positions = from.Park.Positions;
        if (positions.Count == 0) return null;
        var selected = positions.Any(p => p.Name == from.Park.Name) ? from.Park.Name : null;
        return new ImportItem(ImportGroup.Park,
            slot => slot with
            {
                Park = slot.Park with { Positions = [.. positions], Name = selected ?? slot.Park.Name }
            },
            [
                ("Park position", s => s.Park.Name ?? NotSet),
                .. positions.Select(p => ($"Park position {p.Name}", (Func<SlotSettings, string>)(s =>
                    s.Park.Positions.FirstOrDefault(q => q.Name == p.Name) is { } there
                        ? Show(there.Position)
                        : NotSet)))
            ]);
    }

    private static ImportItem? AutoHome(SlotSettings from) => from.AutoHomeSensor is not { } at
        ? null
        : new ImportItem(ImportGroup.Park, slot => slot with { AutoHomeSensor = at },
            [("Home sensor positions", s => s.AutoHomeSensor is { } now ? Show(now) : NotSet)]);

    private static ImportItem? GuideRates(SlotSettings from) => from.GuideRates is not { } rates
        ? null
        : new ImportItem(ImportGroup.Guiding, slot => slot with { GuideRates = rates },
        [
            ("RA guide rate", s => Rate(s.GuideRates?.RightAscensionDegreesPerSecond)),
            ("Declination guide rate", s => Rate(s.GuideRates?.DeclinationDegreesPerSecond))
        ]);

    private static string Pulses(SlotSettings s) => string.Join(", ", s.GuidePulses.Select(p => string.Create(
        CultureInfo.InvariantCulture, $"{p.DegreesPerSecond:0.######}°/s {p.DurationMs}/{p.IntervalMs} ms")));

    private static ImportItem GuidePulses(SlotSettings from) =>
        new(ImportGroup.Guiding, slot => slot with { GuidePulses = from.GuidePulses }, [("Guide pulses", Pulses)]);

    private static ImportItem MoveRates(SlotSettings from) => new(ImportGroup.Guiding,
        slot => slot with { MoveRates = from.MoveRates },
        [("Move rates", s => string.Join(", ", s.MoveRates.Select(r => Show(r))))]);

    private static ImportItem? Connection(SlotSettings from) => from.Transport is not { } transport
        ? null
        : new ImportItem(ImportGroup.Connection, slot => slot with { Transport = transport }, ConnectionFields);

    private static ImportItem? Limits(SlotSettings from) => from.Limits is not { } limits
        ? null
        : new ImportItem(ImportGroup.Limits, slot => slot with { Limits = limits },
        [
            ("Lowest altitude", s => Show(s.Limits?.MinimumAltitudeDegrees)),
            ("Flip Angle East of meridian", s => Show(s.Limits?.HourAngleLimitEastDegrees)),
            ("Flip Angle West of meridian", s => Show(s.Limits?.HourAngleLimitWestDegrees))
        ]);

    private static ImportItem PositionJumpAllowance(SlotSettings from) => new(ImportGroup.Limits,
        slot => slot with { PositionJumpAllowanceDegrees = from.PositionJumpAllowanceDegrees },
        [("Position jump allowance", s => Show(s.PositionJumpAllowanceDegrees))]);

    private static ImportItem SyncLimit(SlotSettings from) => new(ImportGroup.Limits,
        slot => slot with { SyncLimitDegrees = from.SyncLimitDegrees, NoSyncPastMeridian = from.NoSyncPastMeridian },
        [("Largest sync", s => Show(s.SyncLimitDegrees)), ("No sync past meridian", s => s.NoSyncPastMeridian ? "On" : "Off")]);

    private static ImportItem? AxisTravel(SlotSettings from) => from.AxisTravel is not { } travel
        ? null
        : new ImportItem(ImportGroup.Limits, slot => slot with { AxisTravel = travel },
        [
            ("Axis 1 travel", s => Show(s.AxisTravel?.Axis1Degrees)),
            ("Axis 2 lower", s => Show(s.AxisTravel?.Axis2LowerDegrees)),
            ("Axis 2 upper", s => Show(s.AxisTravel?.Axis2UpperDegrees))
        ]);

    private static ImportItem LimitActions(SlotSettings from) => new(ImportGroup.Limits,
        slot => slot with { LimitActions = from.LimitActions },
        [
            ("Limits watched", s => s.LimitActions.On.ToString()),
            ("At the horizon limit", s => s.LimitActions.Horizon.ToString()),
            ("At the meridian limit", s => s.LimitActions.Meridian.ToString())
        ]);

    private static ImportItem? Driver(SlotSettings from)
    {
        var keys = from.DriverSettings.Select(p => p.Key).Where(k => !Kept.Contains(k)).ToList();
        if (keys.Count == 0) return null;
        return new ImportItem(ImportGroup.Driver,
            slot =>
            {
                var driver = (JsonObject)slot.DriverSettings.DeepClone();
                foreach (var key in keys) driver[key] = from.DriverSettings[key]?.DeepClone();
                return slot with { DriverSettings = driver };
            },
            [.. keys.Select(k => (k, (Func<SlotSettings, string>)(s => s.DriverSettings[k]?.ToString() ?? NotSet)))]);
    }
}
