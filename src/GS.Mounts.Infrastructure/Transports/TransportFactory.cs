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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Transports;

/// <summary>Makes the transport a slot's connection settings describe, for the drivers that bring none of their own.</summary>
public static class TransportFactory
{
    /// <summary>A serial port (found through its USB adapter if it has one) or a UDP address, not yet open.</summary>
    /// <exception cref="InvalidOperationException">The settings name no port or address, or are for the simulator.</exception>
    public static ITransport Create(TransportSettings transport) => transport.Kind switch
    {
        TransportKind.Serial => new SerialTransport(
            UsbPorts.PortOf(transport) ?? throw new InvalidOperationException(
                transport.Usb is null
                    ? "No serial port is chosen"
                    : "The USB adapter is not plugged in, and no port name is saved for it"),
            transport.Baud),
        TransportKind.Udp => transport.Udp is { Address.Length: > 0 } udp
            ? new UdpTransport(udp.Address, udp.Port)
            : throw new InvalidOperationException("No network address is chosen"),
        _ => throw new InvalidOperationException($"{transport.Kind} is not a connection to a real mount")
    };
}
