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
using System.Reflection;
using Microsoft.Win32;

namespace GS.Mounts.LocalServer.Com;

/// <summary>
/// Writes the keys of spec section 11.3 to both registry views. The per-user form
/// (HKCU\Software\Classes) exists only for the spike: it needs no elevation, but
/// elevated clients ignore it.
/// </summary>
internal static class ComRegistration
{
    private const string TelescopeCategory = "{5F2A3C41-7FBC-41A3-A04C-31CA94D06407}";
    private const string AppName = "GS.Mounts.LocalServer.exe";

    private static readonly (Type Type, string ProgId, string Description)[] Classes =
    [
        (typeof(Telescope1), "ASCOM.GS.Mounts.Telescope1", "GreenSwamp Mounts 1 (spike)"),
        (typeof(Telescope2), "ASCOM.GS.Mounts.Telescope2", "GreenSwamp Mounts 2 (spike)")
    ];

    public static void Register(bool perUser)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("No process path");
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = OpenRoot(perUser, view);
            using (var appId = root.CreateSubKey($@"APPID\{ComIds.AppId}"))
            {
                appId.SetValue(null, "GreenSwamp Mounts");
                appId.SetValue("AppID", ComIds.AppId);
                appId.SetValue("AuthenticationLevel", 1, RegistryValueKind.DWord);
                appId.SetValue("RunAs", "Interactive User");
                if (perUser) appId.DeleteValue("RunAs"); // RunAs is honoured only from HKLM
            }
            using (var byName = root.CreateSubKey($@"APPID\{AppName}")) byName.SetValue("AppID", ComIds.AppId);

            foreach (var (type, progId, _) in Classes)
            {
                var clsid = type.GUID.ToString("B").ToUpperInvariant();
                using var key = root.CreateSubKey($@"CLSID\{clsid}");
                key.SetValue(null, progId);
                key.SetValue("AppId", ComIds.AppId);
                key.CreateSubKey($@"Implemented Categories\{TelescopeCategory}").Dispose();
                using (var sub = key.CreateSubKey("ProgId")) sub.SetValue(null, progId);
                key.CreateSubKey("Programmable").Dispose();
                using (var sub = key.CreateSubKey("LocalServer32")) sub.SetValue(null, $"\"{exe}\"");
                using var prog = root.CreateSubKey($@"{progId}\CLSID");
                prog.SetValue(null, clsid);
            }
        }
        foreach (var (_, progId, description) in Classes) Profile("Register", progId, description);
    }

    public static void Unregister(bool perUser, bool removeProfile)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = OpenRoot(perUser, view);
            root.DeleteSubKeyTree($@"APPID\{ComIds.AppId}", false);
            root.DeleteSubKeyTree($@"APPID\{AppName}", false);
            foreach (var (type, progId, _) in Classes)
            {
                root.DeleteSubKeyTree($@"CLSID\{type.GUID.ToString("B").ToUpperInvariant()}", false);
                root.DeleteSubKeyTree(progId, false);
            }
        }
        if (removeProfile)
            foreach (var (_, progId, _) in Classes) Profile("Unregister", progId);
    }

    private static RegistryKey OpenRoot(bool perUser, RegistryView view)
    {
        if (!perUser) return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view);
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
        return user.CreateSubKey(@"Software\Classes");
    }

    /// <summary>Late-bound call to the Platform's ASCOM.Utilities.Profile component.</summary>
    private static void Profile(string method, params object[] args)
    {
        var type = Type.GetTypeFromProgID("ASCOM.Utilities.Profile")
                   ?? throw new InvalidOperationException("ASCOM Platform is not installed");
        var profile = Activator.CreateInstance(type)!;
        type.InvokeMember("DeviceType", BindingFlags.SetProperty, null, profile, ["Telescope"]);
        type.InvokeMember(method, BindingFlags.InvokeMethod, null, profile, args);
    }
}
