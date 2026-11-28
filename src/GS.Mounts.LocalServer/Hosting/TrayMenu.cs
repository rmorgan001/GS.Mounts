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
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>What the tray menu does, apart from how it looks.</summary>
/// <param name="slots">The slots.</param>
/// <param name="lifetime">Asked to shut the server down.</param>
/// <param name="confirm">Asks the user a yes-or-no question.</param>
/// <param name="open">Opens a web address in the user's browser.</param>
/// <param name="ui">Address of the user interface, or null if it could not start.</param>
public sealed class TrayMenu(
    SlotManager slots, ServerLifetime lifetime, Func<string, bool> confirm, Action<string> open, Uri? ui)
{
    /// <summary>There is a user interface to open.</summary>
    public bool HasUi => ui is not null;

    public void OpenUi()
    {
        if (ui is not null) open(ui.ToString());
    }

    public void OpenSetup(int slot)
    {
        if (ui is not null) open(new Uri(ui, $"mount/{slot}/setup").ToString());
    }

    /// <summary>Exits, first asking if any client is connected (spec section 11.5).</summary>
    public void Exit()
    {
        var connected = slots.Sessions.Where(s => s.ClientCount > 0)
            .Select(s => $"Mount {s.Slot}: {s.ClientCount} {(s.ClientCount == 1 ? "client" : "clients")}")
            .ToArray();
        if (connected.Length > 0)
        {
            var question = $"Clients are still connected.\n\n{string.Join('\n', connected)}\n\n"
                           + "Stop the mounts and exit?";
            if (!confirm(question)) return;
            StopAll();
        }
        lifetime.RequestShutdown();
    }

    /// <summary>STOP ALL: an emergency stop on every slot.</summary>
    public void StopAll() => slots.EmergencyStopAll();
}
