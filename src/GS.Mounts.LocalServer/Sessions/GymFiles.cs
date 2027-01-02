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
using System.Text.Json;
using System.Text.Json.Serialization;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Gym;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A cable check as it is kept.</summary>
/// <param name="CheckedUtc">When it was last added to.</param>
/// <param name="Home">The home position it was made with, in mount angles.</param>
/// <param name="Mode">The type of mount.</param>
/// <param name="South">The mount was set up south of the equator, where it turns the other way.</param>
/// <param name="Origin">Where its range was counted from, in mount angles.</param>
/// <param name="Cleared">What is clear: <see cref="GymArea.Lines"/>.</param>
/// <param name="Doubt">What has since moved the mount's position, and with it the places that were checked.</param>
public sealed record GymCableRecord(DateTime CheckedUtc, AxisPosition Home, AlignmentMode Mode, bool South,
    AxisPosition Origin, IReadOnlyList<string> Cleared, GymMapDoubt Doubt = GymMapDoubt.None)
{
    /// <summary>
    /// What is clear, counted from the origin of now; null if the check was of another home, type of mount or
    /// hemisphere.
    /// </summary>
    public GymArea? AreaFor(AxisPosition home, AlignmentMode mode, bool south, AxisPosition origin)
    {
        // An origin is home or whole degrees from it, so that the places can be counted from another.
        static bool Same(AxisPosition a, AxisPosition b) =>
            Math.Abs(a.Axis1Degrees - b.Axis1Degrees) < 0.01 && Math.Abs(a.Axis2Degrees - b.Axis2Degrees) < 0.01;
        if (mode != Mode || south != South || !Same(home, Home)) return null;
        var (axis1, axis2) = ((int)Math.Round(origin.Axis1Degrees - Origin.Axis1Degrees),
            (int)Math.Round(origin.Axis2Degrees - Origin.Axis2Degrees));
        return Same(origin, new(Origin.Axis1Degrees + axis1, Origin.Axis2Degrees + axis2))
            ? (axis1, axis2) == (0, 0) ? GymArea.From(Cleared) : GymArea.From(Cleared).CountedFrom(axis1, axis2)
            : null;
    }
}

/// <summary>A run of Gym as it is kept.</summary>
/// <param name="StartedUtc">When it started.</param>
/// <param name="EndedUtc">When it ended.</param>
/// <param name="End">How.</param>
/// <param name="Tests">What came of each test, in order.</param>
/// <param name="Print">The settings it was made with.</param>
public sealed record GymRunRecord(
    DateTime StartedUtc, DateTime EndedUtc, GymEnd End, IReadOnlyList<GymTestRecord> Tests, GymPrint Print);

/// <summary>
/// What Gym keeps of a mount between sessions, in files of its own. Nothing here throws: a file that cannot be read is
/// put aside and counts as none, and one that cannot be written is said in the log.
/// </summary>
/// <param name="folder">The folder, which need not exist; null keeps everything in memory.</param>
/// <param name="slot">The mount.</param>
/// <param name="monitor">Where trouble with a file is logged.</param>
internal sealed class GymFiles(string? folder, int slot, IMonitor? monitor = null)
{
    /// <summary>The runs kept.</summary>
    public const int MostRuns = 50;

    private const int Format = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false), new PlainValue() }
    };

    private sealed record Content<T>(int Format, T Value);

    private sealed record MapContent(IReadOnlyList<int> Axis1, IReadOnlyList<int> Axis2, IReadOnlyList<GymMark> Marks,
        GymMapDoubt Doubt = GymMapDoubt.None);

    private readonly Lock _gate = new();
    // Each is read once, and then kept here: a file another program holds does not change what is known.
    private GymCableRecord? _cable;
    private GearMap? _map;
    private List<GymRunRecord>? _runs;
    private bool _cableRead;

    /// <summary>The cable check, or null if none was made or it cannot be read.</summary>
    public GymCableRecord? Cable()
    {
        lock (_gate)
        {
            if (!_cableRead) _cable = Read<GymCableRecord>("cable", record =>
            {
                _ = GymArea.From(record.Cleared);
                double[] angles = [record.Home.Axis1Degrees, record.Home.Axis2Degrees,
                    record.Origin.Axis1Degrees, record.Origin.Axis2Degrees];
                if (!angles.All(double.IsFinite)) throw new FormatException("An angle is not a number");
            });
            _cableRead = true;
            return _cable;
        }
    }

    /// <summary>Keeps a cable check in place of the last.</summary>
    public void Save(GymCableRecord record)
    {
        lock (_gate)
        {
            (_cable, _cableRead) = (record, true);
            Write("cable", record);
        }
    }

    /// <summary>The places that were checked may have moved with the mount's position. Nothing if there are none.</summary>
    public void CableMayBeOff(GymMapDoubt why)
    {
        lock (_gate)
        {
            if (Cable() is { } record && record.Doubt != why) Save(record with { Doubt = why });
        }
    }

    /// <summary>A copy of the gear map, with nothing used if none was kept or it cannot be read.</summary>
    public GearMap Map()
    {
        lock (_gate)
        {
            return KeptMap().Copy();
        }
    }

    private GearMap KeptMap()
    {
        if (_map is null)
        {
            GearMap? kept = null;
            Read<MapContent>("map", content => kept = GearMap.From(content.Axis1, content.Axis2, content.Marks, content.Doubt));
            _map = kept ?? new GearMap();
        }
        return _map;
    }

    /// <summary>Keeps a copy of a gear map in place of the last, whose doubt it takes over.</summary>
    public void Save(GearMap map)
    {
        lock (_gate)
        {
            var copy = map.Copy();
            // Nothing for an empty one: a new map is in no doubt.
            if (copy.Doubt == GymMapDoubt.None) copy.MayBeOff(KeptMap().Doubt);
            _map = copy;
            WriteMap();
        }
    }

    /// <summary>The map that is kept may no longer line up with the gears.</summary>
    public void MapMayBeOff(GymMapDoubt why)
    {
        lock (_gate)
        {
            if (KeptMap().MayBeOff(why)) WriteMap();
        }
    }

    private void WriteMap() => Write("map",
        new MapContent(_map!.AllTimes(Axis.Axis1), _map.AllTimes(Axis.Axis2), _map.Marks, _map.Doubt));

    /// <summary>The last runs, oldest first.</summary>
    public IReadOnlyList<GymRunRecord> Runs()
    {
        lock (_gate) return [.. Kept()];
    }

    /// <summary>Keeps a run. The oldest goes when there are more than <see cref="MostRuns"/>.</summary>
    public void Add(GymRunRecord run)
    {
        lock (_gate)
        {
            var runs = Kept();
            runs.Add(run);
            if (runs.Count > MostRuns) runs.RemoveRange(0, runs.Count - MostRuns);
            Write("runs", runs);
        }
    }

    private List<GymRunRecord> Kept() => _runs ??= Read<List<GymRunRecord>>("runs", runs =>
    {
        if (runs.Any(run => run is null || run.Tests.Any(test => test is null)))
            throw new FormatException("The list has an empty entry");
    }) ?? [];

    private T? Read<T>(string name, Action<T> check) where T : class
    {
        if (PathOf(name) is not { } path) return null;
        try
        {
            if (!File.Exists(path)) return null;
            var content = JsonSerializer.Deserialize<Content<T>>(File.ReadAllText(path), Options)
                          ?? throw new JsonException("The file holds nothing");
            if (content.Format != Format) throw new JsonException($"Format {content.Format} is not known");
            check(content.Value);
            return content.Value;
        }
        catch (Exception e)
        {
            Log($"{path} cannot be read and is not used: {e.Message}");
            SetAside(path);
            return null;
        }
    }

    // So that the next write does not take the place of what a later version, or a repair, could still read.
    private void SetAside(string path)
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
        }
        catch (Exception e)
        {
            Log($"{path} could not be put aside: {e.Message}");
        }
    }

    // Whole or not at all.
    private void Write<T>(string name, T value)
    {
        if (PathOf(name) is not { } path) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Content<T>(Format, value), Options));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e)
        {
            Log($"{path} could not be written: {e.Message}");
        }
    }

    private string? PathOf(string name) => folder is null ? null : Path.Combine(folder, $"{name}{slot}.json");

    private void Log(string message) => monitor?.Log(
        MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, slot, "Gym|" + message);

    // What goes into a reason's text is a number or text. Without this it would come back as a piece of JSON.
    private sealed class PlainValue : JsonConverter<object>
    {
        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.Number => reader.GetDouble(),
                JsonTokenType.String => reader.GetString()!,
                _ => throw new JsonException("A figure is a number or text")
            };

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value is IConvertible and not string and not bool and not char and not DateTime and not Enum)
                writer.WriteNumberValue(Convert.ToDouble(value, CultureInfo.InvariantCulture));
            else writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
        }
    }
}
