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
using System.Text.Json.Serialization;
using GS.Mounts.Abstractions.Monitoring;

namespace GS.Mounts.Infrastructure.Alerts;

/// <summary>The file the alerts are kept in between runs.</summary>
internal sealed class AlertFile(string path)
{
    /// <summary>Its name in the data folder.</summary>
    public const string Name = "notices.json";

    private const int Version = 1;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) }
    };

    private sealed record Content(int Version, IReadOnlyList<Alert> Alerts);

    /// <summary>The alerts saved, or none if there is no file. Throws if it cannot be understood.</summary>
    public IReadOnlyList<Alert> Read()
    {
        if (!File.Exists(path)) return [];
        var content = JsonSerializer.Deserialize<Content>(File.ReadAllText(path), Options)
                      ?? throw new JsonException("The file holds nothing");
        if (content.Version != Version) throw new JsonException($"Version {content.Version} is not known");
        if (content.Alerts.Any(a => a is null)) throw new JsonException("The list has an empty entry");
        return content.Alerts;
    }

    /// <summary>Replaces the file, whole or not at all.</summary>
    public void Write(IReadOnlyList<Alert> alerts)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(new Content(Version, alerts), Options));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>Moves an unreadable file out of the way. Says where, or why it stays.</summary>
    public string SetAside()
    {
        try
        {
            File.Move(path, path + ".bad", overwrite: true);
            return $"The old file is {path}.bad";
        }
        catch (Exception e)
        {
            return $"The old file could not be set aside: {e.Message}";
        }
    }
}
