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
using GS.Mounts.Abstractions.Monitoring;
using System.Net;
using System.Net.Sockets;
using System.Text;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.Infrastructure.Cdc;

/// <summary>Cartes du Ciel's server over TCP; each call connects, sends one line and reads the answer.</summary>
public sealed class TcpCartesDuCiel(IMonitor? monitor = null) : ICartesDuCiel
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(250);

    /// <inheritdoc />
    public async Task<(double Latitude, double Longitude, double Elevation)> GetObsAsync(
        string address, int port, CancellationToken cancellationToken) =>
        CartesDuCielProtocol.ParseObs(await Ask(address, port, "GETOBS", cancellationToken));

    /// <inheritdoc />
    public async Task SetObsAsync(string address, int port, double latitude, double longitude, double elevation,
        CancellationToken cancellationToken)
    {
        // The place is the mount's own, so it is not logged; only that it was sent, and where.
        UiLog.Write(monitor, 0, "SendSiteToCartesDuCiel", $"{address}:{port}");
        CartesDuCielProtocol.CheckReply(
            await Ask(address, port, CartesDuCielProtocol.SetCommand(latitude, longitude, elevation), cancellationToken));
    }

    private static async Task<string> Ask(string address, int port, string command, CancellationToken cancellationToken)
    {
        if (!IPAddress.TryParse(address, out var ip)) throw new ArgumentException("The address is not an IP address", nameof(address));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Wait);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(ip, port, limit.Token);
            var stream = client.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes(command + "\r\n"), limit.Token);
            // A reply can come in pieces: take them until a line ends, the program stops sending or it goes quiet.
            var buffer = new byte[1024];
            var length = 0;
            while (length < buffer.Length)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
                if (length > 0) idle.CancelAfter(Quiet);
                int read;
                try
                {
                    read = await stream.ReadAsync(buffer.AsMemory(length), idle.Token);
                }
                catch (OperationCanceledException) when (length > 0 && !limit.IsCancellationRequested)
                {
                    break;
                }
                if (read == 0) break;
                length += read;
                if (buffer.AsSpan(0, length).IndexOf((byte)'\n') >= 0) break;
            }
            return Encoding.ASCII.GetString(buffer, 0, length);
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new IOException("Cartes du Ciel did not answer; is it running with its server on?", e);
        }
    }
}
