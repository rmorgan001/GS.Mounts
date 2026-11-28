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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Phd;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A slot's guide steps from PHD2, for its pulse chart. It needs no mount connected.</summary>
public sealed class PhdFeed(TimeProvider time) : IDisposable
{
    /// <summary>How many steps are kept.</summary>
    public const int Kept = 500;

    private readonly Lock _gate = new();
    private readonly Queue<PhdStep> _steps = [];
    private Phd2Client? _client;
    private CancellationTokenSource? _wanted;
    private PhdLink _link;
    private string? _message;
    private long _number;
    private bool _disposed;

    /// <summary>The connection and its latest steps.</summary>
    public PhdState Read()
    {
        lock (_gate) return new PhdState(_link, _message, [.. _steps]);
    }

    /// <summary>Connects, unless connected or connecting. The task ends once the attempt has.</summary>
    public Task Connect(PhdSettings phd)
    {
        CancellationTokenSource wanted;
        lock (_gate)
        {
            if (_disposed || _link is PhdLink.Connecting or PhdLink.Connected) return Task.CompletedTask;
            wanted = _wanted = new CancellationTokenSource();
            _link = PhdLink.Connecting;
            _message = null;
            _steps.Clear();
        }
        return Run(phd, wanted);
    }

    /// <summary>Disconnects.</summary>
    public void Disconnect()
    {
        lock (_gate)
        {
            _wanted?.Cancel();
            _wanted = null;
            _client?.Dispose();
            _client = null;
            _link = PhdLink.Off;
            _message = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Disconnect();
        }
    }

    private async Task Run(PhdSettings phd, CancellationTokenSource wanted)
    {
        var token = wanted.Token;
        try
        {
            // Known only after connecting, and needed to turn pixels into arc seconds.
            double scale = 0;
            var client = await Phd2Client.ConnectAsync(phd.Host, phd.Port,
                (ra, dec) => Add(wanted, ra, dec, Volatile.Read(ref scale)), token).ConfigureAwait(false);
            try
            {
                Volatile.Write(ref scale, await client.GetPixelScaleAsync(token).ConfigureAwait(false));
            }
            catch
            {
                client.Dispose();
                throw;
            }
            lock (_gate)
            {
                if (_wanted != wanted)
                {
                    client.Dispose();
                    return;
                }
                _client = client;
                _link = PhdLink.Connected;
            }
            await client.Closed.ConfigureAwait(false);
            Fail(wanted, "The connection to PHD2 has closed");
        }
        catch (PhdException e)
        {
            Fail(wanted, e.Message);
        }
        catch (OperationCanceledException)
        {
            // Disconnected meanwhile.
        }
    }

    private void Add(CancellationTokenSource wanted, double ra, double dec, double scale)
    {
        if (scale <= 0) return;
        lock (_gate)
        {
            if (_wanted != wanted) return;
            _steps.Enqueue(new PhdStep(++_number, time.GetUtcNow().UtcDateTime, ra * scale, dec * scale));
            if (_steps.Count > Kept) _steps.Dequeue();
        }
    }

    private void Fail(CancellationTokenSource wanted, string why)
    {
        lock (_gate)
        {
            // A disconnect asked for is not a failure.
            if (_wanted != wanted) return;
            _client?.Dispose();
            _client = null;
            _wanted = null;
            _link = PhdLink.Failed;
            _message = why;
        }
    }
}
