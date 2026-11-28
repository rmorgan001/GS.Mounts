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
using System.Globalization;
using System.Resources;
using GS.Mounts.Localization;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>The tray's words, in the language of the calling thread.</summary>
public static class TrayText
{
    private static readonly ResourceManager Resources = new(typeof(Strings));

    private static string Get(string key) => Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    private static string Format(string key, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), values);

    public static string AppName => Get("AppName");

    public static string StopAll => Get("StopAll");

    public static string Open => Get("TrayOpen");

    public static string Exit => Get("TrayExit");

    public static string ConfirmStopAll => Get("ConfirmStopAll");

    public static string Setup(int slot) => Format("TraySetup", slot);

    public static string Clients(int slot, int count) => Format(count == 1 ? "TrayClient" : "TrayClients", slot, count);

    public static string Question(string clients) => Format("TrayQuestion", clients);
}
