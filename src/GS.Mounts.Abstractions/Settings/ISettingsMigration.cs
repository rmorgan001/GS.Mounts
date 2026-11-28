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

namespace GS.Mounts.Abstractions.Settings;

/// <summary>
/// One step from a schema version to the next, on the raw JSON: the classes describe only the current version.
/// </summary>
public interface ISettingsMigration
{
    /// <summary>The version this step starts from; it produces the next.</summary>
    int From { get; }

    /// <summary>Changes the object in place. For the file, its root; for a driver, its settings object.</summary>
    void Apply(JsonObject root);
}
