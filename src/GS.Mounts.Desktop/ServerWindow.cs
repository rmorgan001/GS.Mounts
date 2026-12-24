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
using System.IO.Pipes;
using System.Net;
using System.Text;

namespace GS.Mounts.Desktop;

// What the server says to the desktop window, over the pipe the window listens on for other launches. This file is
// compiled into both programs, so that they cannot come to differ.
internal static class ServerWindow
{
    private const string Closed = "closed ";

    /// <summary>The pipe of this user's window: a second user has a window, and a pipe, of their own.</summary>
    public static string PipeName => "GreenSwampMounts.Desktop." + Environment.UserName;

    /// <summary>Tells the window, if one is running, that the server at this address has closed.</summary>
    public static void Tell(Uri server, string? pipeName = null)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName ?? PipeName, PipeDirection.Out);
            // Briefly: with no window there is no pipe, and the server is on its way out.
            pipe.Connect(500);
            var bytes = Encoding.UTF8.GetBytes(Closed + server.AbsoluteUri);
            pipe.Write(bytes, 0, bytes.Length);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>The server a message says has closed, or null if the message is something else.</summary>
    public static Uri? ClosedServer(string message) =>
        message.StartsWith(Closed, StringComparison.Ordinal) && Uri.TryCreate(message[Closed.Length..], UriKind.Absolute, out var server)
            ? server
            : null;

    /// <summary>
    /// Whether a window showing an address is showing the server that closed: the same port on this computer, by any of
    /// its names. A window on another computer's server stays open.
    /// </summary>
    public static bool Shows(Uri showing, Uri server) => showing.Port == server.Port && (showing.IsLoopback || IsThisComputer(showing.DnsSafeHost));

    private static bool IsThisComputer(string host)
    {
        if (string.Equals(host, Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var address)) return false;
        return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Any(a => a.Address.Equals(address));
    }

    /// <summary>Whether a page of the server is its Notices page, which a pop-out shows in the main window.</summary>
    public static bool IsNotices(Uri page) => page.AbsolutePath.TrimEnd('/') == "/notices";
}
