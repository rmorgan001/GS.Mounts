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
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>The settings file's JSON.</summary>
internal static class SettingsJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false), new FiniteNumbers()
        }
    };

    // A number too large for a double, such as 1e400, is read as infinity, which no JSON can be written of. It is
    // refused here as any other value that cannot be read is, with its path.
    private sealed class FiniteNumbers : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var number = reader.GetDouble();
            return double.IsFinite(number) ? number : throw new JsonException();
        }

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    public static T Copy<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;

    public static JsonNode ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, Options)!;

    /// <summary>
    /// The new object laid over the old, so that fields this build does not know are kept. A driver's settings are
    /// held whole, so they replace what was there.
    /// </summary>
    public static JsonNode? Merge(JsonNode? old, JsonNode? current)
    {
        if (old is not JsonObject before || current is not JsonObject after) return current?.DeepClone();
        var result = (JsonObject)before.DeepClone();
        foreach (var (name, value) in after)
        {
            var existing = result.Select(p => p.Key)
                .Where(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
            var previous = existing.Count > 0 ? result[existing[^1]] : null;
            foreach (var key in existing) result.Remove(key);
            result[name] = name switch
            {
                // A map of names chosen by the user is held whole too: a name taken out of it is to go from the file.
                "driverSettings" or "gamepadButtons" => value?.DeepClone(),
                "positions" => MergeNamed(previous, value),
                _ => Merge(previous, value)
            };
        }
        return result;
    }

    // Park positions are matched by name, so that each keeps its own unknown fields.
    private static JsonNode? MergeNamed(JsonNode? old, JsonNode? current)
    {
        if (old is not JsonArray before || current is not JsonArray after) return current?.DeepClone();
        return new JsonArray([.. after.Select(item => Merge(
            before.FirstOrDefault(b => b is JsonObject && JsonNode.DeepEquals(b["name"], item?["name"])), item))]);
    }

    /// <summary>The node at a path such as <c>park.positions[0].name</c>, with the object or array holding it.</summary>
    public static bool Find(JsonObject root, string path, out JsonNode? parent, out string step, out JsonNode? node)
    {
        parent = null;
        step = "";
        node = root;
        foreach (var part in path.Replace("[", ".").Replace("]", "").Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            parent = node;
            switch (parent)
            {
                case JsonObject o:
                    var key = o.Select(p => p.Key)
                        .LastOrDefault(k => k.Equals(part, StringComparison.OrdinalIgnoreCase));
                    if (key is null) return false;
                    (step, node) = (key, o[key]);
                    break;
                case JsonArray a when int.TryParse(part, CultureInfo.InvariantCulture, out var i) && i < a.Count:
                    (step, node) = (part, a[i]);
                    break;
                default:
                    return false;
            }
        }
        return true;
    }

    public static string Show(JsonNode? node) => node?.ToJsonString() ?? "null";
}
