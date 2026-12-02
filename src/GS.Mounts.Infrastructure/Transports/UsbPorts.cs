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
using GS.Mounts.Abstractions.Settings;
using Microsoft.Win32;

namespace GS.Mounts.Infrastructure.Transports;

/// <summary>Finds the COM port a USB serial adapter is on now, which changes when it is plugged into another socket.</summary>
public static class UsbPorts
{
    /// <summary>The adapter's COM port, or null if it is not plugged in or has no port name.</summary>
    public static string? PortOf(UsbAdapter adapter)
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var device = Registry.LocalMachine.OpenSubKey(
            $@"SYSTEM\CurrentControlSet\Enum\USB\VID_{adapter.Vid:X4}&PID_{adapter.Pid:X4}\{adapter.Serial}\Device Parameters");
        return device?.GetValue("PortName") as string is { Length: > 0 } name && IsPlugged(name) ? name : null;
    }

    // The registry keeps the name of an adapter that has been unplugged; only the ports that exist now are real.
    private static bool IsPlugged(string name) =>
        System.IO.Ports.SerialPort.GetPortNames().Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The port a slot's serial settings point at: its adapter's port if it has one, else the saved port name.</summary>
    public static string? PortOf(TransportSettings transport) =>
        (transport.Usb is { } usb ? PortOf(usb) : null) ?? (transport.FallbackPort is { Length: > 0 } port ? port : null);
}
