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
/// <param name="VendorId">USB vendor id.</param>
/// <param name="ProductId">USB product id.</param>
/// <param name="SerialNumber">USB serial number.</param>
public sealed record UsbAdapter(ushort VendorId, ushort ProductId, string SerialNumber);

/// <summary>How a slot reaches its mount (spec section 14.1).</summary>
public sealed record TransportSettings
{
    /// <summary>Connection kind.</summary>
    public required TransportKind Kind { get; init; }

    /// <summary>USB adapter, when it has a serial number.</summary>
    public UsbAdapter? Adapter { get; init; }

    /// <summary>COM port name, used for adapters without a serial number.</summary>
    public string? PortName { get; init; }

    /// <summary>Serial speed.</summary>
    public int BaudRate { get; init; } = 115200;

    /// <summary>Network address.</summary>
    public string? Address { get; init; }

    /// <summary>Network port.</summary>
    public int? Port { get; init; }
}
