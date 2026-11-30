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
namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The boxes of one health check's thresholds.</summary>
public sealed class HealthRow(string name, bool hasRed = true)
{
    /// <summary>The check.</summary>
    public string Name => name;

    /// <summary>It has a red threshold to choose.</summary>
    public bool HasRed => hasRed;

    public string Amber { get; set; } = "";

    public string Red { get; set; } = "";
}
