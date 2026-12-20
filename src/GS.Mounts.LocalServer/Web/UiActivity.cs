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
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Web;

/// <summary>
/// Whether the user interface still needs a server COM started: while it holds a mount, even with no browser
/// open, and for a while after a browser was last there.
/// </summary>
public static class UiActivity
{
    /// <summary>The clock timestamp of the last activity, or null if there has been none.</summary>
    public static Func<long?> Of(SlotManager slots, CircuitTracker circuits, IMountClock clock) =>
        () => slots.Sessions.Any(s => s.IsConnected(MountPanel.Client) || s.IsConnected(MountPanel.PhoneClient))
            ? clock.GetTimestamp()
            : circuits.LastActivity;
}
