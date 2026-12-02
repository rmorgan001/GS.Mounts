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
using System.Net;
using System.Net.Sockets;
using GS.Mounts.Abstractions.Link;

namespace GS.Mounts.Infrastructure.Transports;

/// <summary>
/// A mount reached over UDP, as the Sky-Watcher Wi-Fi adapters are: every write is one datagram and every reply comes in
/// one, which this holds as a stream of bytes for the link. Only a link may call it.
/// </summary>
public sealed class UdpTransport(string address, int port) : ITransport
{
    private readonly Queue<byte> _received = new();
    private readonly byte[] _datagram = new byte[2048];
    private Socket? _socket;

    /// <inheritdoc />
    public bool IsOpen => _socket is not null;

    /// <inheritdoc />
    public string Description => $"UDP {address}:{port}";

    /// <inheritdoc />
    public string? ExclusiveKey => $"udp:{address.Trim().ToLowerInvariant()}:{port}";

    /// <inheritdoc />
    public int BytesToRead
    {
        get
        {
            var socket = _socket;
            if (socket is null) return 0;
            try
            {
                return _received.Count + socket.Available;
            }
            catch (SocketException)
            {
                return _received.Count;
            }
        }
    }

    /// <inheritdoc />
    public void Open()
    {
        Close();
        var target = Dns.GetHostAddresses(address.Trim())
                         .FirstOrDefault(a => a.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
                     ?? throw new SocketException((int)SocketError.HostNotFound);
        var socket = new Socket(target.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { SendTimeout = 1000 };
        try
        {
            // A connected datagram socket takes replies from the mount alone.
            socket.Connect(new IPEndPoint(target, port));
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        _socket = socket;
    }

    /// <inheritdoc />
    public void Close()
    {
        var socket = Interlocked.Exchange(ref _socket, null);
        _received.Clear();
        socket?.Dispose();
    }

    /// <inheritdoc />
    public void Write(ReadOnlySpan<byte> data)
    {
        var socket = _socket ?? throw new InvalidOperationException("The connection is not open");
        socket.Send(data);
    }

    /// <inheritdoc />
    public int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var socket = _socket ?? throw new InvalidOperationException("The connection is not open");
        if (buffer.IsEmpty) return 0;
        if (_received.Count == 0 && !TakeDatagram(socket, timeout)) return 0;
        var count = Math.Min(buffer.Length, _received.Count);
        for (var i = 0; i < count; i++) buffer[i] = _received.Dequeue();
        return count;
    }

    // Waits up to the timeout for a datagram and holds its bytes. False if none came.
    private bool TakeDatagram(Socket socket, TimeSpan timeout)
    {
        try
        {
            var microseconds = (int)Math.Clamp(timeout.TotalMicroseconds, 0, int.MaxValue);
            if (!socket.Poll(microseconds, SelectMode.SelectRead)) return false;
            var length = socket.Receive(_datagram);
            foreach (var b in _datagram.AsSpan(0, length)) _received.Enqueue(b);
            return length > 0;
        }
        catch (SocketException e) when (e.SocketErrorCode is SocketError.ConnectionReset or SocketError.WouldBlock or SocketError.TimedOut)
        {
            // An ICMP "port unreachable" from the last send shows up here; it is the same as no reply.
            return false;
        }
    }

    /// <inheritdoc />
    public void DiscardInput()
    {
        _received.Clear();
        var socket = _socket;
        if (socket is null) return;
        try
        {
            while (socket.Available > 0) socket.Receive(_datagram);
        }
        catch (SocketException)
        {
            // Nothing more to throw away.
        }
    }

    /// <inheritdoc />
    public void Dispose() => Close();
}
