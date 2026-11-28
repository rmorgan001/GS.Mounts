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
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.LocalServer.Web;

/// <summary>Stay on top through Win32, as GS Point3D Web does it.</summary>
public sealed class WindowPin : IWindowPin
{
    // How long the browser may take to show a new title in its window's caption.
    private static readonly TimeSpan FindTimeout = TimeSpan.FromSeconds(2);

    private static readonly nint Topmost = -1;
    private static readonly nint NotTopmost = -2;
    private const uint NoSize = 0x0001;
    private const uint NoMove = 0x0002;
    private const uint NoActivate = 0x0010;

    public bool IsSupported => true; // the server is a Windows program

    public async Task<nint> FindAndPinAsync(string title)
    {
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            var window = Find(title);
            if (window != 0) return Pin(window, true) ? window : 0;
            if (Stopwatch.GetElapsedTime(started) >= FindTimeout) return 0;
            await Task.Delay(60).ConfigureAwait(false);
        }
    }

    public bool Pin(nint window, bool onTop) =>
        window != 0 && IsWindow(window)
        && SetWindowPos(window, onTop ? Topmost : NotTopmost, 0, 0, 0, 0, NoMove | NoSize | NoActivate);

    // The first visible top-level window whose caption holds the text, or zero.
    private static nint Find(string text)
    {
        nint found = 0;
        var caption = new StringBuilder(512);
        EnumWindowsProc each = (window, _) =>
        {
            if (!IsWindowVisible(window)) return true;
            caption.Clear();
            if (GetWindowText(window, caption, caption.Capacity) <= 0
                || !caption.ToString().Contains(text, StringComparison.Ordinal)) return true;
            found = window;
            return false;
        };
        EnumWindows(each, 0);
        GC.KeepAlive(each);
        return found;
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool EnumWindowsProc(nint window, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc each, nint parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
