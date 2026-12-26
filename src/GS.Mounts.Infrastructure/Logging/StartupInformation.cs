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
using System.Runtime.InteropServices;
using System.Security.Principal;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Monitoring;
using Microsoft.Win32;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>What the log records at startup (spec section 14.2).</summary>
public static class StartupInformation
{
    /// <summary>Logs each fact as a server entry.</summary>
    public static void Log(IMonitor monitor, IReadOnlyList<string> arguments)
    {
        foreach (var line in Lines(arguments))
            monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, 0, line);
    }

    /// <summary>
    /// GSServer's entry naming the program and its version, which the log tools read: device Ui, category Interface,
    /// method .ctor and the assembly's full name.
    /// </summary>
    public static void Identify(IMonitor monitor, System.Reflection.Assembly program) => monitor.Log(
        MonitorDevice.Ui, MonitorCategory.Interface, MonitorType.Information, 0, program.FullName ?? "", ".ctor");

    /// <summary>
    /// What begins a session log: the program's own entry, as <see cref="Identify"/> writes it, and one naming
    /// GS.Mounts and the mount's ProgIds, which GSServer's logs do not have. Slot 0 is the server's own log.
    /// </summary>
    public static IReadOnlyList<LogHeaderLine> Header(System.Reflection.Assembly program, int slot) => slot == 0
        // The server's log gets its program entry from Identify, as the first thing the server logs.
        ? [new(MonitorDevice.Server, MonitorCategory.Server, "Identity", "GS.Mounts|Server")]
        :
        [
            new(MonitorDevice.Ui, MonitorCategory.Interface, ".ctor", program.FullName ?? ""),
            new(MonitorDevice.Server, MonitorCategory.Server, "Identity",
                $"GS.Mounts|Mount|{slot}|ASCOM ProgID|{SlotLabel.ProgId(slot)}|API ProgID|{SlotLabel.ApiProgId(slot)}")
        ];

    /// <summary>The installed ASCOM Platform's version, or null.</summary>
    public static string? AscomPlatformVersion()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var ascom = machine.OpenSubKey(@"SOFTWARE\ASCOM");
        return ascom?.GetValue("PlatformVersion")?.ToString();
    }

    /// <summary>One line per fact.</summary>
    public static IReadOnlyList<string> Lines(IReadOnlyList<string> arguments)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32);
        using var ascom = machine.OpenSubKey(@"SOFTWARE\ASCOM");
        return
        [
            $"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
            $".NET: {RuntimeInformation.FrameworkDescription}",
            $"Process: {(Environment.Is64BitProcess ? 64 : 32)}-bit, id {Environment.ProcessId}",
            // Masked, as the account of the computer has them: the log is sent to others in a support package.
            $"User: {NameMask.Account(identity.Name)}",
            $"Elevated: {elevated}",
            $"Arguments: {NameMask.Path(string.Join(' ', arguments))}",
            $"ASCOM Platform: {ascom?.GetValue("PlatformVersion") ?? "not found"}"
        ];
    }
}
