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
using GS.Mounts.Abstractions.Settings;
using Microsoft.Win32;

namespace GS.Mounts.LocalServer.Com;

/// <summary>The ASCOM Profile, which the Chooser reads.</summary>
public interface IAscomProfile
{
    bool IsRegistered(string progId);
    void Register(string progId, string description);
    void Unregister(string progId);
}

/// <summary>The Platform's ASCOM.Utilities.Profile component, called late bound.</summary>
public sealed class AscomProfile : IAscomProfile
{
    public void Register(string progId, string description) => Call("Register", progId, description);

    public void Unregister(string progId) => Call("Unregister", progId);

    public bool IsRegistered(string progId) => (bool)Call("IsRegistered", progId)!;

    private static object? Call(string method, params object[] arguments)
    {
        var type = Type.GetTypeFromProgID("ASCOM.Utilities.Profile")
                   ?? throw new InvalidOperationException("The ASCOM Platform is not installed");
        var profile = Activator.CreateInstance(type)!;
        type.InvokeMember("DeviceType", BindingFlags.SetProperty, null, profile, ["Telescope"]);
        return type.InvokeMember(method, BindingFlags.InvokeMethod, null, profile, arguments);
    }
}

/// <summary>COM and Chooser registration (spec section 11.3).</summary>
public static class ComRegistration
{
    private const string TelescopeCategory = "{5F2A3C41-7FBC-41A3-A04C-31CA94D06407}";
    private const string ProgramName = "GS.Mounts.LocalServer.exe";

    /// <summary>
    /// Registers in both registry views, and the telescopes with the Chooser. A per-user registration needs no
    /// elevation, but elevated clients do not see it.
    /// </summary>
    public static void Register(string exePath, bool machineWide, IAscomProfile profile, Func<int, SlotSettings> slot)
    {
        foreach (var view in Views)
        {
            using var root = OpenClassesRoot(machineWide, view);
            Write(root, exePath, machineWide);
        }
        RegisterProfiles(profile, slot);
    }

    /// <summary>Removes what <see cref="Register"/> wrote. A failure in one view does not spare the other.</summary>
    public static void Unregister(bool machineWide, IAscomProfile? profile)
    {
        foreach (var view in Views)
        {
            using var root = OpenClassesRoot(machineWide, view);
            Remove(root);
        }
        if (profile is not null) UnregisterProfiles(profile);
    }

    /// <summary>Writes the keys under a classes root.</summary>
    public static void Write(RegistryKey classesRoot, string exePath, bool machineWide)
    {
        using (var application = classesRoot.CreateSubKey($@"APPID\{ComIds.AppId}"))
        {
            application.SetValue(null, "GreenSwamp Mounts");
            application.SetValue("AppID", ComIds.AppId);
            application.SetValue("AuthenticationLevel", 1, RegistryValueKind.DWord);
            // One process for elevated and other clients. Windows honours it only for the whole machine.
            if (machineWide) application.SetValue("RunAs", "Interactive User");
            else application.DeleteValue("RunAs", throwOnMissingValue: false);
        }
        using (var byName = classesRoot.CreateSubKey($@"APPID\{ProgramName}"))
            byName.SetValue("AppID", ComIds.AppId);

        foreach (var served in ComClasses.All)
        {
            var id = Id(served);
            using var key = classesRoot.CreateSubKey($@"CLSID\{id}");
            key.SetValue(null, served.ProgId);
            key.SetValue("AppId", ComIds.AppId);
            if (served.IsTelescope) key.CreateSubKey($@"Implemented Categories\{TelescopeCategory}").Dispose();
            using (var sub = key.CreateSubKey("ProgId")) sub.SetValue(null, served.ProgId);
            key.CreateSubKey("Programmable").Dispose();
            using (var sub = key.CreateSubKey("LocalServer32")) sub.SetValue(null, $"\"{exePath}\"");
            using var programId = classesRoot.CreateSubKey($@"{served.ProgId}\CLSID");
            programId.SetValue(null, id);
        }
    }

    /// <summary>Removes the keys from under a classes root.</summary>
    public static void Remove(RegistryKey classesRoot)
    {
        classesRoot.DeleteSubKeyTree($@"APPID\{ComIds.AppId}", throwOnMissingSubKey: false);
        classesRoot.DeleteSubKeyTree($@"APPID\{ProgramName}", throwOnMissingSubKey: false);
        foreach (var served in ComClasses.All)
        {
            classesRoot.DeleteSubKeyTree($@"CLSID\{Id(served)}", throwOnMissingSubKey: false);
            classesRoot.DeleteSubKeyTree(served.ProgId, throwOnMissingSubKey: false);
        }
    }

    public static void RegisterProfiles(IAscomProfile profile, Func<int, SlotSettings> slot)
    {
        foreach (var served in ComClasses.All.Where(c => c.IsTelescope))
            profile.Register(served.ProgId, Description(slot(served.Slot)));
    }

    public static void UnregisterProfiles(IAscomProfile profile)
    {
        foreach (var served in ComClasses.All.Where(c => c.IsTelescope)) profile.Unregister(served.ProgId);
    }

    /// <summary>What the Chooser shows for a slot (spec section 13.3).</summary>
    public static string Description(SlotSettings slot)
    {
        var what = "(not configured)";
        if (slot.IsConfigured)
        {
            what = string.IsNullOrWhiteSpace(slot.DisplayName) ? slot.DriverId! : slot.DisplayName;
            var port = slot.Transport?.Kind switch
            {
                TransportKind.Serial => slot.Transport.FallbackPort,
                TransportKind.Udp => slot.Transport.Udp?.Address,
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(port)) what += $" ({port})";
        }
        return $"GreenSwamp Mounts {slot.Slot} \u2013 {what}";
    }

    private static RegistryView[] Views => [RegistryView.Registry64, RegistryView.Registry32];

    private static string Id(ComClass served) => served.Type.GUID.ToString("B").ToUpperInvariant();

    private static RegistryKey OpenClassesRoot(bool machineWide, RegistryView view)
    {
        if (machineWide) return RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view);
        using var user = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view);
        return user.CreateSubKey(@"Software\Classes");
    }
}
