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

    public static string AlertsEntry(int open) => Format("TrayAlerts", open);

    /// <summary>"GS Mounts - 1 error, 2 warnings", or the program's name with nothing open.</summary>
    public static string Tooltip(int errors, int warnings)
    {
        var parts = new List<string>();
        if (errors > 0) parts.Add(Format(errors == 1 ? "TrayError" : "TrayErrors", errors));
        if (warnings > 0) parts.Add(Format(warnings == 1 ? "TrayWarning" : "TrayWarnings", warnings));
        return parts.Count == 0 ? AppName : "GS Mounts - " + string.Join(", ", parts);
    }

    public static string Support => Get("Support");

    public static string UseSupportData => Get("TrayUseSupportData");

    public static string RecentFolders => Get("TrayRecentFolders");

    public static string SimulateAll => Get("TraySimulateAll");

    public static string UseOwnData => Get("TrayUseOwnData");

    public static string NoSettings => Get("TrayNoSettings");

    public static string OwnFolder => Get("TrayOwnFolder");

    /// <summary>The question after a change, with the COM clients a restart would disconnect, if any.</summary>
    public static string Restart(string clients) => clients.Length == 0
        ? Get("TrayRestart")
        : Format("TrayRestartClients", clients) + "\n\n" + Get("TrayRestart");

    public static string SupportCopy => Get("SupportCopy");

    public static string SupportPackage => Get("SupportPackage");

    public static string CopyUnavailable => Get("SupportUnavailable");

    public static string CopyMade(string path) => Format("SupportCopyMade", path);

    public static string PackageMade(string path) => Format("SupportPackageMade", path);

    public static string Setup(int slot) => Format("TraySetup", slot);

    public static string Clients(int slot, int count) => Format(count == 1 ? "TrayClient" : "TrayClients", slot, count);

    public static string Question(string clients) => Format("TrayQuestion", clients);
}
