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
using System.Net;
using System.Net.Sockets;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Ports for the tests' web servers. Asking the system for a free one and letting it go gave two tests the same
/// one when they ran together; each is handed out here once.
/// </summary>
internal static class TestPort
{
    // Below the range Windows gives to outgoing connections.
    private static int _last = Random.Shared.Next(20000, 40000);

    public static int Next()
    {
        while (true)
        {
            var port = Interlocked.Increment(ref _last);
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
                listener.Stop();
                return port;
            }
            catch (SocketException)
            {
                // Someone else has it.
            }
        }
    }
}
