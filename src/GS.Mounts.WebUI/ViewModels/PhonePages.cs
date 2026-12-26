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

/// <summary>
/// Where each page of the phone is, for the View menu that every one of them has. The 3D model and the pole-star
/// clock open over the hand control and are asked of it; the others are pages of their own.
/// </summary>
public static class PhonePages
{
    /// <summary>The address of a page of a mount's.</summary>
    /// <param name="slot">The mount.</param>
    /// <param name="view">model, polar, gauges, actions or settings; null for the hand control itself.</param>
    public static string Address(int slot, string? view) => view switch
    {
        null => $"hc/{slot}",
        "model" or "polar" => $"hc/{slot}?view={view}",
        _ => $"hc/{slot}/{view}"
    };
}
