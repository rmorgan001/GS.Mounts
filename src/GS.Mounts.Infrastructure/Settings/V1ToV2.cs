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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Settings;

/// <summary>
/// Version 1 held a slot's site as plain values. Version 2 holds a link to a saved site or values of the slot's own,
/// so each old site becomes the slot's own.
/// </summary>
internal sealed class V1ToV2 : ISettingsMigration
{
    private static readonly (string Old, string New)[] Renamed =
        [("latitudeDegrees", "latitudeDeg"), ("longitudeDegrees", "longitudeDeg"), ("elevationMetres", "elevationM")];

    public int From => 1;

    public void Apply(JsonObject root)
    {
        foreach (var slot in (root["slots"] as JsonArray ?? []).OfType<JsonObject>())
        {
            // Anything but an object is left for loading to reject.
            if (slot["site"] is not JsonObject old) continue;
            var own = (JsonObject)old.DeepClone();
            foreach (var (before, after) in Renamed)
            {
                if (!own.ContainsKey(before)) continue;
                var value = own[before];
                own.Remove(before);
                own[after] = value;
            }
            // 180 degrees east is held as 180 degrees west.
            if (own["longitudeDeg"] is JsonValue east && east.TryGetValue(out double degrees) && degrees == 180)
                own["longitudeDeg"] = -180;
            slot["site"] = new JsonObject { ["mode"] = "Custom", ["siteId"] = null, ["custom"] = own };
        }
    }
}
