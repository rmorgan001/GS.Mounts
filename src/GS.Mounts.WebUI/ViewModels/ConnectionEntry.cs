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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>A slot's serial port or network address as a person chooses it, on Slot Setup and in the wizard.</summary>
/// <param name="ports">The serial ports there are now.</param>
/// <param name="saved">The connection saved for the slot.</param>
public sealed class ConnectionEntry(Func<IReadOnlyList<SerialPortChoice>> ports, Func<TransportSettings?> saved)
{
    // What a connection not yet chosen shows: GSServer's speed, and the usual address of Sky-Watcher's Wi-Fi adapter.
    private const int UsualBaud = 115200;
    private const string UsualAddress = "192.168.4.1";
    private const int UsualNetworkPort = 11880;

    private (TransportKind, string, string, string, string) _shown;
    private string _shownPort = "";

    /// <summary>The serial ports found.</summary>
    public IReadOnlyList<SerialPortChoice> Present { get; private set; } = [];

    /// <summary>Why the ports could not be listed, or null.</summary>
    public string? PortsProblem { get; private set; }

    /// <summary>No serial port was found.</summary>
    public bool NoPorts => Present.Count == 0;

    /// <summary>Cable or network.</summary>
    public TransportKind Kind { get; set; } = TransportKind.Serial;

    /// <summary>The serial port chosen.</summary>
    public string SerialPort { get; set; } = "";

    /// <summary>The line speed.</summary>
    public string Baud { get; set; } = "";

    /// <summary>The network address.</summary>
    public string NetworkAddress { get; set; } = "";

    /// <summary>The network port.</summary>
    public string NetworkPort { get; set; } = "";

    /// <summary>A box differs from what was shown.</summary>
    public bool Changed => Boxes != _shown;

    /// <summary>The ports to choose from, those saved or chosen but not there now among them.</summary>
    public IReadOnlyList<PortOption> PortOptions =>
    [
        .. Present.Select(p => new PortOption(p.Port, p.Adapter is not null, Present: true)),
        .. new[] { _shownPort, SerialPort }.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(port => port.Length > 0 && !Present.Any(p => SamePort(p.Port, port)))
            .Select(port => new PortOption(port, Usb: false, Present: false))
    ];

    /// <summary>The line speeds to choose from.</summary>
    public IReadOnlyList<string> BaudChoices
    {
        get
        {
            string[] usual = ["9600", "19200", "38400", "57600", "115200", "230400"];
            return Baud.Length == 0 || usual.Contains(Baud) ? usual : [.. usual, Baud];
        }
    }

    private (TransportKind, string, string, string, string) Boxes =>
        (Kind, SerialPort, Baud, NetworkAddress, NetworkPort);

    /// <summary>Shows a saved connection, or the usual values where there is none.</summary>
    public void Show(TransportSettings? connection)
    {
        // A computer whose ports cannot be listed still shows, and saves, the settings.
        try
        {
            Present = ports();
            PortsProblem = null;
        }
        catch (Exception e)
        {
            Present = [];
            PortsProblem = e.Message;
        }
        var serial = connection is { Kind: TransportKind.Serial } ? connection : null;
        Kind = connection?.Kind == TransportKind.Udp ? TransportKind.Udp : TransportKind.Serial;
        // An adapter is shown on the port it is on now, which need not be the one saved.
        SerialPort = Present.FirstOrDefault(p => serial?.Usb is { } usb && p.Adapter == usb)?.Port
                     ?? Spelled(serial?.FallbackPort ?? "");
        Baud = Text(serial?.Baud ?? UsualBaud);
        NetworkAddress = connection?.Udp?.Address ?? UsualAddress;
        NetworkPort = Text(connection?.Udp?.Port ?? UsualNetworkPort);
        _shownPort = SerialPort;
        _shown = Boxes;
    }

    /// <summary>Takes the boxes as they stand to be what is held, so that putting one back is a change.</summary>
    public void Keep() => (_shown, _shownPort) = (Boxes, SerialPort);

    /// <summary>Lists the ports again, keeping what was chosen.</summary>
    public void RefreshPorts()
    {
        Present = ports();
        (_shownPort, SerialPort) = (Spelled(_shownPort), Spelled(SerialPort));
        _shown.Item2 = Spelled(_shown.Item2);
        var usb = saved() is { Kind: TransportKind.Serial, Usb: { } own } ? own : null;
        if (SerialPort != _shownPort || Present.FirstOrDefault(p => usb is not null && p.Adapter == usb) is not { } found)
            return;
        // Shown, not chosen: it counts as no change of the owner's.
        SerialPort = _shownPort = found.Port;
        _shown.Item2 = found.Port;
    }

    /// <summary>The connection as the boxes have it, over what is saved; null when no port is chosen.</summary>
    /// <exception cref="FormatException">A number cannot be read.</exception>
    public TransportSettings? Typed(TransportSettings? over)
    {
        if (Kind == TransportKind.Udp)
            return new TransportSettings
            {
                Kind = TransportKind.Udp, Baud = over?.Baud ?? UsualBaud,
                Udp = new UdpEndpoint(NetworkAddress.Trim(), Whole(NetworkPort, "Network port"))
            };
        // A port left as shown keeps the adapter saved with it, which may not be plugged in now.
        var kept = over is { Kind: TransportKind.Serial } && SerialPort == _shownPort ? over.Usb : null;
        var adapter = kept ?? Present.FirstOrDefault(p => p.Port == SerialPort)?.Adapter;
        if (SerialPort.Length == 0 && adapter is null) return null;
        return new TransportSettings
        {
            Kind = TransportKind.Serial, Usb = adapter, Baud = Whole(Baud, "Baud rate"),
            FallbackPort = SerialPort.Length == 0 ? null : SerialPort
        };
    }

    // Windows takes no notice of the case of a port's name.
    private static bool SamePort(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // The name as the computer writes it, if the port is there.
    private string Spelled(string port) => Present.FirstOrDefault(p => SamePort(p.Port, port))?.Port ?? port;

    private static string Text(int value) => value.ToString(CultureInfo.CurrentCulture);

    private static int Whole(string text, string name) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var value)
            ? value
            : throw new FormatException($"{name} must be a whole number");
}
