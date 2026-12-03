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
using System.Runtime.InteropServices;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using Microsoft.Win32;

namespace GS.Mounts.Infrastructure.Transports;

/// <summary>A device entry of the registry and the port name kept in it.</summary>
public sealed record UsbEntry(string Enumerator, string Device, string Instance, string? Port);

/// <summary>Finds the COM port a USB serial adapter is on now, which changes when it is plugged into another socket.</summary>
public static class UsbPorts
{
    private const string Enumerated = @"SYSTEM\CurrentControlSet\Enum\";
    private const string Usb = "USB";
    // FTDI's own driver, as many mount cables use, lists its ports apart.
    private const string Ftdi = "FTDIBUS";

    /// <summary>The serial ports there are now, each with its USB adapter's identity if the adapter has one.</summary>
    public static IReadOnlyList<SerialPortChoice> Present()
    {
        var names = System.IO.Ports.SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p.Length).ThenBy(p => p, StringComparer.Ordinal).ToList();
        var adapters = AdaptersOn(Entries(_ => true), IsPresent);
        return [.. names.Select(name => new SerialPortChoice(name, adapters.GetValueOrDefault(name)))];
    }

    /// <summary>
    /// The adapter a device entry of the registry is for, or null if it has no serial number of its own: Windows then
    /// makes up a name with ampersands in it, which belongs to the socket.
    /// </summary>
    public static UsbAdapter? AdapterOf(string enumerator, string device, string instance)
    {
        var parts = device.Split(enumerator == Ftdi ? '+' : '&');
        if (parts.Length != (enumerator == Ftdi ? 3 : 2)) return null;
        var serial = enumerator == Ftdi ? parts[2] : instance;
        return serial.Length > 0 && !serial.Contains('&') && Id(parts[0], "VID_") is { } vid && Id(parts[1], "PID_") is { } pid
            ? new UsbAdapter(vid, pid, serial)
            : null;
    }

    /// <summary>
    /// The adapters among the entries that are plugged in, by port name. The registry keeps the entry, port name and
    /// all, of every adapter there has been.
    /// </summary>
    /// <param name="entries">Device entries of the registry.</param>
    /// <param name="present">Whether the device of an instance path is there now.</param>
    public static IReadOnlyDictionary<string, UsbAdapter> AdaptersOn(IEnumerable<UsbEntry> entries, Func<string, bool> present)
    {
        var found = new Dictionary<string, UsbAdapter>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (AdapterOf(entry.Enumerator, entry.Device, entry.Instance) is { } adapter && entry.Port is { } port
                && present($@"{entry.Enumerator}\{entry.Device}\{entry.Instance}"))
                found[port] = adapter;
        }
        return found;
    }

    /// <summary>Whether Windows has the device of an instance path now.</summary>
    public static bool IsPresent(string instance) => OperatingSystem.IsWindows() && CM_Locate_DevNode(out _, instance, 0) == 0;

    [DllImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNode(out uint deviceInstance, string deviceId, int flags);

    private static ushort? Id(string part, string prefix) =>
        part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && ushort.TryParse(part.AsSpan(prefix.Length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    // The entries of the adapters wanted that have a serial number.
    private static IEnumerable<UsbEntry> Entries(Func<UsbAdapter, bool> wanted)
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var enumerator in new[] { Usb, Ftdi })
        {
            using var devices = Registry.LocalMachine.OpenSubKey(Enumerated + enumerator);
            foreach (var device in devices?.GetSubKeyNames() ?? [])
            {
                using var instances = devices!.OpenSubKey(device);
                foreach (var instance in instances?.GetSubKeyNames() ?? [])
                {
                    if (AdapterOf(enumerator, device, instance) is { } adapter && wanted(adapter))
                        yield return new(enumerator, device, instance, PortName($@"{enumerator}\{device}\{instance}"));
                }
            }
        }
    }

    /// <summary>The adapter's COM port, or null if it is not plugged in or has no port name.</summary>
    public static string? PortOf(UsbAdapter adapter)
    {
        bool Same(UsbAdapter other) => other.Vid == adapter.Vid && other.Pid == adapter.Pid
            && string.Equals(other.Serial, adapter.Serial, StringComparison.OrdinalIgnoreCase);
        var name = AdaptersOn(Entries(Same), IsPresent).Keys.FirstOrDefault();
        return name is not null && IsPlugged(name) ? name : null;
    }

    private static string? PortName(string instance)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var device = Registry.LocalMachine.OpenSubKey(Enumerated + instance + @"\Device Parameters");
        return device?.GetValue("PortName") as string is { Length: > 0 } name ? name : null;
    }

    // The registry keeps the name of an adapter that has been unplugged; only the ports that exist now are real.
    private static bool IsPlugged(string name) =>
        System.IO.Ports.SerialPort.GetPortNames().Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The port a slot's serial settings point at: its adapter's port if it has one, else the saved port name.</summary>
    public static string? PortOf(TransportSettings transport) =>
        (transport.Usb is { } usb ? PortOf(usb) : null) ?? (transport.FallbackPort is { Length: > 0 } port ? port : null);
}
