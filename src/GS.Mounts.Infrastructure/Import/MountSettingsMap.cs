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
using GS.Mounts.Core.Pointing;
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

    /// <param name="from">
    /// The mount copied from, its site as values and no position of its saved as Default.
    /// </param>
    /// <param name="sameDriver">Both mounts use the same driver, so that its options mean the same.</param>
    /// <param name="turn">A position of the source's, as the given slot's axes would be driven to it.</param>
    /// <param name="settle">
    /// The given slot as it takes positions <paramref name="turn"/> has turned, and those positions as they are saved
    /// with it: its own and the new ones made for one latitude, which is noted.
    /// </param>
    /// <param name="holds">Whether the source says anything of a setting, by its name in a file.</param>
    public static IEnumerable<Func<ImportItem?>> From(
        SlotSettings from, bool sameDriver, Func<SlotSettings, AxisPosition, AxisPosition> turn,
        Func<SlotSettings, IReadOnlyList<ParkPosition>, (SlotSettings, IReadOnlyList<ParkPosition>)> settle,
        Func<string, bool> holds)
    {
        var items = new List<(string Setting, Func<ImportItem?> Item)>
        {
            ("site", () => Site(from)), ("park", () => Park(from, turn, settle)), ("autoHomeSensor", () => AutoHome(from)),
            ("guideRates", () => GuideRates(from)), ("guidePulses", () => GuidePulses(from)),
            ("moveRates", () => MoveRates(from)), ("transport", () => Connection(from)), ("limits", () => Limits(from)),
            ("syncLimitDegrees", () => SyncLimit(from)), ("noSyncPastMeridian", () => SyncPastMeridian(from)),
            ("positionJumpAllowanceDegrees", () => PositionJumpAllowance(from)), ("axisTravel", () => AxisTravel(from)),
            ("limitActions", () => LimitActions(from))
        };
        if (sameDriver) items.Add(("driverSettings", () => Driver(from)));
        return items.Where(i => holds(i.Setting)).Select(i => i.Item);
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

    private static ImportItem? Park(
        SlotSettings from, Func<SlotSettings, AxisPosition, AxisPosition> turn,
        Func<SlotSettings, IReadOnlyList<ParkPosition>, (SlotSettings, IReadOnlyList<ParkPosition>)> settle)
    {
        var positions = from.Park.Positions;
        if (positions.Count == 0) return null;
        if (positions.GroupBy(p => p.Name).Any(g => g.Count() > 1))
            throw new RejectedValueException("Park positions: two positions have the same name");
        var selected = positions.Any(p => p.Name == from.Park.Name) ? from.Park.Name : null;
        return new ImportItem(ImportGroup.Park,
            target =>
            {
                // One note of the hemisphere serves everything saved, so these and the mount's own are made to go
                // together.
                var (slot, imported) = settle(
                    target, [.. positions.Select(p => p with { Position = turn(target, p.Position) })]);
                // A position the source does not have is this mount's own, and stays.
                ParkPosition[] merged =
                [
                    .. slot.Park.Positions.Select(own => imported.FirstOrDefault(p => p.Name == own.Name) ?? own),
                    .. imported.Where(p => slot.Park.Positions.All(own => own.Name != p.Name))
                ];
                return slot with { Park = slot.Park with { Positions = merged, Name = selected ?? slot.Park.Name } };
            },
            [
                ("Park position", s => DefaultPark.NameOf(s.Park)),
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
            ("Flip Angle West of meridian", s => Show(s.Limits?.HourAngleLimitWestDegrees)),
            ("GoTo side near the meridian", s => s.Limits is { } l ? Side(l.GotoSideNearMeridian) : NotSet),
            ("Keep the side for moves under", s => Show(s.Limits?.KeepSideMaxMoveDegrees))
        ]);

    // The options in the words of the Setup page.
    private static string Side(GotoSide side) => side switch
    {
        GotoSide.NormalKeepSmall => "Normal side, keep for small moves",
        GotoSide.Normal => "Normal side",
        GotoSide.Shortest => "Shortest move",
        _ => "Keep current side"
    };

    private static ImportItem PositionJumpAllowance(SlotSettings from) => new(ImportGroup.Limits,
        slot => slot with { PositionJumpAllowanceDegrees = from.PositionJumpAllowanceDegrees },
        [("Position jump allowance", s => Show(s.PositionJumpAllowanceDegrees))]);

    private static ImportItem SyncLimit(SlotSettings from) => new(ImportGroup.Limits,
        slot => slot with { SyncLimitDegrees = from.SyncLimitDegrees },
        [("Largest sync", s => Show(s.SyncLimitDegrees))]);

    private static ImportItem SyncPastMeridian(SlotSettings from) => new(ImportGroup.Limits,
        slot => slot with { NoSyncPastMeridian = from.NoSyncPastMeridian },
        [("No sync past meridian", s => s.NoSyncPastMeridian ? "On" : "Off")]);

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
            ("At the horizon limit", s => Action(s.LimitActions.Horizon, s.LimitActions.HorizonPark)),
            ("At the meridian limit", s => Action(s.LimitActions.Meridian, s.LimitActions.MeridianPark)),
            ("Tracking past the limit", s => Show(s.LimitActions.TrackingLimitDegrees)),
            ("Keep clear of the meridian limit by", s => Show(s.LimitActions.TrackingLimitMarginMinutes)),
            ("Horizon limit refuses slews", s => s.LimitActions.HorizonLimitsSlews ? "On" : "Off")
        ]);

    private static ImportItem? Driver(SlotSettings from)
    {
        var keys = from.DriverSettings.Select(p => p.Key)
            .Where(k => !Kept.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList();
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
