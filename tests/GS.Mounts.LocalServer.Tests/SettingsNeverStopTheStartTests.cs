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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Every value of a full settings.json and sites.json is replaced in turn by each of a number of bad ones, and the
/// files are loaded as a start does it, with the installed drivers. Nothing is written, as thousands of files are read;
/// what a save makes of such values is in the tests of the settings and the sites.
/// </summary>
public sealed class SettingsNeverStopTheStartTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("gsm-bad-values-").FullName;

    public void Dispose() => FolderCleanUp.Delete(_folder);

    // The whole file is then a damaged one.
    private const string HalfACharacter = "\"\\ud800\"";

    public static TheoryData<string> BadValues =>
    [
        "1e400", "1e30", "99999999999999999999", "null", "\"x\"", "[null]", HalfACharacter
    ];

    private static readonly IMountDriverFactory[] Drivers =
        [new SimulatorDriverFactory(), new SkyWatcherDriverFactory()];

    [Theory]
    [MemberData(nameof(BadValues))]
    public void No_value_in_the_settings_stops_the_start(string bad)
    {
        var full = Full();
        var failed = new List<string>();
        foreach (var path in Paths(full, "").ToList())
        {
            var text = With(full, path, bad);
            Try(path, failed, () =>
            {
                Put("settings.json", text);
                var data = Load();
                // The mount that was not touched is there.
                var other = path.StartsWith("slots.0", StringComparison.Ordinal) ? 2 : 1;
                if (bad != HalfACharacter && path is not ("slots" or "schemaVersion"))
                    data.Settings.GetSlot(other).DisplayName.ShouldBe($"mount {other}");
            });
        }

        failed.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(BadValues))]
    public void No_value_in_the_sites_stops_the_start(string bad)
    {
        var full = JsonNode.Parse("""
            { "schemaVersion": 1, "nextId": 3, "appVersion": "0.1.13", "sites": [
              { "id": 1, "name": "first", "latitudeDeg": 1, "longitudeDeg": 2, "elevationM": 3, "temperatureC": 4,
                "createdUtc": "2026-01-01T00:00:00Z", "modifiedUtc": "2026-01-01T00:00:00Z",
                "horizon": [ { "azimuthDeg": 0, "altitudeDeg": 10 }, { "azimuthDeg": 90, "altitudeDeg": 20 } ] },
              { "id": 2, "name": "second", "latitudeDeg": 1, "longitudeDeg": 2, "elevationM": 3 } ] }
            """)!.AsObject();
        var failed = new List<string>();
        foreach (var path in Paths(full, "").ToList())
        {
            var text = With(full, path, bad);
            Try(path, failed, () =>
            {
                Put("sites.json", text);
                var data = Load();
                if (bad != HalfACharacter && path is not ("sites" or "schemaVersion")
                    && !path.StartsWith("sites.1", StringComparison.Ordinal))
                    data.Sites.GetAll().ShouldContain(s => s.Name == "second");
                data.Sites.Create(new SiteInput("new", 1, 2, 3));
            });
        }

        failed.ShouldBeEmpty();
    }

    // Everything that was read is looked at, which copies it by way of JSON as a save does.
    private (SettingsService Settings, SiteManager Sites) Load()
    {
        var settings = new SettingsService(_folder, Drivers, memoryOnly: true);
        _ = settings.Server;
        for (var slot = 1; slot <= SlotSettings.SlotCount; slot++) _ = settings.GetSlot(slot);
        settings.NoteSlot(1, s => s);
        return (settings, new SiteManager(_folder, settings, memoryOnly: true));
    }

    private static void Try(string path, List<string> failed, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            failed.Add($"{path}: {e.GetType().Name} {e.Message.Split('\n')[0]}");
        }
    }

    private void Put(string name, string text)
    {
        foreach (var file in Directory.GetFiles(_folder)) File.Delete(file);
        File.WriteAllText(Path.Combine(_folder, name), text);
    }

    // A server and two mounts with every setting there is: the ones that are usually left out are given a value.
    private static JsonObject Full()
    {
        var slots = new JsonArray();
        foreach (var driver in Drivers)
        {
            var values = new JsonObject { ["version"] = driver.SettingsVersion, ["mountType"] = "GermanPolar" };
            foreach (var field in driver.Settings.Fields.Where(f => !f.Key.Contains('.') && values[f.Key] is null))
                values[field.Key] = field.Type switch
                {
                    SettingFieldType.Boolean => false,
                    SettingFieldType.Integer or SettingFieldType.Number => field.Minimum ?? 1,
                    SettingFieldType.Choice => field.Choices![0],
                    _ => "text"
                };
            slots.Add(JsonSerializer.SerializeToNode(new SlotSettings
            {
                Slot = slots.Count + 1,
                DriverId = driver.DriverId,
                DisplayName = $"mount {slots.Count + 1}",
                Transport = new TransportSettings
                {
                    Kind = TransportKind.Serial, FallbackPort = "COM5", Usb = new UsbAdapter(1, 2, "S")
                },
                HomePosition = new AxisPosition(1, 2),
                AutoHomeSensor = new AxisPosition(30, 30),
                Limits = new LimitSettings(10, 7, 8),
                GuideRates = new GuideRateSettings(0.001, 0.002),
                Site = SlotSite.Of(new CustomSite { LatitudeDeg = 51, LongitudeDeg = 1, ElevationM = 5 }),
                Park = new ParkSettings
                {
                    Positions = [new ParkPosition("Roof", new AxisPosition(60, 70))], Name = "Roof", AtPark = true,
                    South = false, Latitude = 51
                },
                DriverSettings = values
            }, Written));
        }
        return new JsonObject
        {
            ["schemaVersion"] = SettingsService.CurrentVersion, ["appVersion"] = "0.1.13",
            ["server"] = JsonSerializer.SerializeToNode(new ServerSettings(), Written), ["slots"] = slots
        };
    }

    private static readonly JsonSerializerOptions Written = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    // Every value, and every object and list. Of a list its first two.
    private static IEnumerable<string> Paths(JsonNode? node, string at)
    {
        if (at.Length > 0) yield return at;
        var start = at.Length > 0 ? at + "." : "";
        var inside = node switch
        {
            JsonObject o => o.SelectMany(p => Paths(p.Value, start + p.Key)),
            JsonArray a => a.Take(2).SelectMany((item, i) => Paths(item, start + i)),
            _ => []
        };
        foreach (var path in inside) yield return path;
    }

    private static string With(JsonObject full, string path, string bad)
    {
        var copy = (JsonObject)full.DeepClone();
        var parts = path.Split('.');
        JsonNode at = copy;
        foreach (var part in parts[..^1]) at = at is JsonArray list ? list[int.Parse(part)]! : at[part]!;
        // The value itself is put in the text, as no node can hold every one of them.
        if (at is JsonArray items) items[int.Parse(parts[^1])] = "BAD VALUE";
        else at[parts[^1]] = "BAD VALUE";
        return copy.ToJsonString().Replace("\"BAD VALUE\"", bad);
    }
}
