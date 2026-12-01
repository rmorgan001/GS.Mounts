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

/// <summary>Version 3 gives each slot a "health" object, empty while the defaults are used.</summary>
internal sealed class V2ToV3 : ISettingsMigration
{
    public int From => 2;

    public void Apply(JsonObject root)
    {
        foreach (var slot in (root["slots"] as JsonArray ?? []).OfType<JsonObject>())
            slot["health"] ??= new JsonObject();
    }
}
