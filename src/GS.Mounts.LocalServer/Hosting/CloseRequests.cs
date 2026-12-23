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
using System.Windows.Forms;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// Takes WM_CLOSE on the tray's thread as a request to shut down. The server has no main window, so without this the message that
/// taskkill and others post to ask a program to close did nothing. Taking it also keeps it from destroying the tray's windows.
/// </summary>
internal sealed class CloseRequests(Action close) : IMessageFilter
{
    private const int WmClose = 0x0010;

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WmClose) return false;
        close();
        return true;
    }
}
