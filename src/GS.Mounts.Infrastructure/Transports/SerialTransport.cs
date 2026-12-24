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
using System.IO.Ports;
using GS.Mounts.Abstractions.Link;

namespace GS.Mounts.Infrastructure.Transports;

/// <summary>A serial port as a mount's byte stream. Only a link may call it (spec section 7).</summary>
public sealed class SerialTransport : ITransport
{
    private readonly SerialPort _port;

    /// <summary>A port that is not yet open: 8 data bits, no parity, one stop bit, no flow control unless told otherwise.</summary>
    public SerialTransport(string portName, int baud, Handshake handshake = Handshake.None, bool dtr = false, bool rts = false)
    {
        if (string.IsNullOrWhiteSpace(portName)) throw new ArgumentException("A serial port needs a name", nameof(portName));
        PortName = portName.Trim();
        _port = new SerialPort(PortName, baud, Parity.None, 8, StopBits.One)
        {
            Handshake = handshake,
            DtrEnable = dtr,
            RtsEnable = rts,
            Encoding = System.Text.Encoding.ASCII,
            WriteTimeout = 1000,
            ReadTimeout = 100
        };
    }

    /// <summary>The port's name, such as COM3.</summary>
    public string PortName { get; }

    /// <inheritdoc />
    public bool IsOpen => _port.IsOpen;

    /// <inheritdoc />
    public string Description => $"{PortName} at {_port.BaudRate} baud";

    /// <inheritdoc />
    public string? ExclusiveKey => PortName.ToUpperInvariant();

    /// <inheritdoc />
    public int BytesToRead => _port.IsOpen ? _port.BytesToRead : 0;

    /// <inheritdoc />
    public void Open()
    {
        try
        {
            _port.Open();
        }
        catch (FileNotFoundException e)
        {
            // Windows says it "could not find file 'COM3'", which tells nobody what to look at.
            throw new FileNotFoundException($"{PortName} is not there (is the cable unplugged?)", e.FileName, e);
        }
    }

    /// <inheritdoc />
    public void Close()
    {
        try
        {
            if (_port.IsOpen) _port.Close();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // A port that has gone (an unplugged adapter) is closed all the same; Open reports what is wrong next time.
        }
    }

    /// <inheritdoc />
    public void Write(ReadOnlySpan<byte> data) => _port.Write(data.ToArray(), 0, data.Length);

    /// <inheritdoc />
    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        if (buffer.IsEmpty) return 0;
        // Bytes already waiting are taken at once; otherwise wait up to the timeout for the first.
        if (_port.BytesToRead == 0)
        {
            _port.ReadTimeout = (int)Math.Clamp(timeout.TotalMilliseconds, 1, int.MaxValue);
            try
            {
                var first = _port.ReadByte();
                if (first < 0) return 0;
                buffer[0] = (byte)first;
            }
            catch (TimeoutException)
            {
                return 0;
            }
            var more = _port.BytesToRead;
            if (more == 0 || buffer.Length == 1) return 1;
            var array = new byte[Math.Min(more, buffer.Length - 1)];
            var read = _port.Read(array, 0, array.Length);
            array.AsSpan(0, read).CopyTo(buffer[1..]);
            return 1 + read;
        }
        var bytes = new byte[Math.Min(_port.BytesToRead, buffer.Length)];
        var count = _port.Read(bytes, 0, bytes.Length);
        bytes.AsSpan(0, count).CopyTo(buffer);
        return count;
    }

    /// <inheritdoc />
    public void DiscardInput()
    {
        if (_port.IsOpen) _port.DiscardInBuffer();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Close();
        _port.Dispose();
    }
}
