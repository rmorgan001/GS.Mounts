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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>The chosen park position may not change while the mount is on its way anywhere.</summary>
internal static class ParkGuard
{
    public static void RequireStill(MountSession session, ParkSettings before, ParkSettings after)
    {
        if (Chosen(before) != Chosen(after) && session.ActiveOrNull?.Layer.Slewing == true)
            throw new SettingsException("The chosen park position cannot change while the mount is slewing");
    }

    private static (string?, ParkPosition?) Chosen(ParkSettings park) =>
        (park.Name, park.Positions.FirstOrDefault(p => p.Name == park.Name));
}
