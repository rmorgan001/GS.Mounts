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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>Kind of connection to a mount.</summary>
public enum TransportKind
{
    /// <summary>The built-in simulator.</summary>
    Simulated,
    /// <summary>A serial port, usually a USB adapter.</summary>
    Serial,
    /// <summary>UDP over a network.</summary>
    Udp
}

/// <summary>Identity of a USB serial adapter, which survives a change of COM port.</summary>
/// <param name="Vid">USB vendor id.</param>
/// <param name="Pid">USB product id.</param>
/// <param name="Serial">USB serial number.</param>
public sealed record UsbAdapter(ushort Vid, ushort Pid, string Serial);

/// <summary>A mount reached over a network.</summary>
/// <param name="Address">Host name or IP address.</param>
/// <param name="Port">UDP port.</param>
public sealed record UdpEndpoint(string Address, int Port);

/// <summary>How a slot reaches its mount (spec section 14.1).</summary>
public sealed record TransportSettings
{
    /// <summary>Connection kind.</summary>
    public required TransportKind Kind { get; init; }

    /// <summary>USB adapter, when it has a serial number.</summary>
    public UsbAdapter? Usb { get; init; }

    /// <summary>COM port name, used for adapters without a serial number.</summary>
    public string? FallbackPort { get; init; }

    /// <summary>Serial speed.</summary>
    public int Baud { get; init; } = 115200;

    /// <summary>Network address of a UDP mount.</summary>
    public UdpEndpoint? Udp { get; init; }
}
