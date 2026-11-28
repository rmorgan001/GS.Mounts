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
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GS.Mounts.Infrastructure.Phd;

/// <summary>PHD2 refused a request, failed to settle, or went away.</summary>
public sealed class PhdException(string message) : Exception(message);

/// <summary>
/// A connection to PHD2's event server: one JSON object a line, events and the answers to JSON-RPC requests.
/// Only what the charts and dithering need.
/// </summary>
public sealed class Phd2Client : IDisposable
{
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(10);
    // PHD2 reports the end of settling itself; this much longer and it has not.
    private static readonly TimeSpan SettleMargin = TimeSpan.FromSeconds(10);

    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _asked = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile TaskCompletionSource<JsonObject>? _settled;
    private int _id;

    private Phd2Client(TcpClient tcp)
    {
        _tcp = tcp;
        _stream = tcp.GetStream();
    }

    /// <summary>
    /// A guide frame's error in right ascension and declination, in guide camera pixels. Raised on the reading
    /// thread.
    /// </summary>
    public event Action<double, double>? GuideStep;

    /// <summary>Ends when the connection does.</summary>
    public Task Closed => _closed.Task;

    /// <summary>Connects.</summary>
    public static async Task<Phd2Client> ConnectAsync(
        string host, int port, Action<double, double>? guideStep = null, CancellationToken cancellationToken = default)
    {
        var tcp = new TcpClient();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Answer);
            await tcp.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            tcp.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw new PhdException($"PHD2 at {host}:{port} did not answer: "
                                   + (e is OperationCanceledException ? "timed out" : e.Message));
        }
        var client = new Phd2Client(tcp);
        client.GuideStep += guideStep;
        _ = Task.Run(client.Read, CancellationToken.None);
        return client;
    }

    /// <summary>Arc seconds of sky in one guide camera pixel.</summary>
    public async Task<double> GetPixelScaleAsync(CancellationToken cancellationToken = default)
    {
        var answer = await Ask("get_pixel_scale", null, cancellationToken).ConfigureAwait(false);
        return answer["result"] is JsonValue value && value.TryGetValue(out double scale) && scale > 0
            ? scale
            : throw new PhdException("PHD2 does not know its pixel scale");
    }

    /// <summary>Dithers and waits until PHD2 has settled.</summary>
    public async Task DitherAsync(double pixels, double settlePixels, double settleSeconds, double timeoutSeconds,
        CancellationToken cancellationToken = default)
    {
        var settled = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _settled = settled;
        await Ask("dither", new JsonObject
        {
            ["amount"] = pixels,
            ["raOnly"] = false,
            ["settle"] = new JsonObject
            {
                ["pixels"] = settlePixels, ["time"] = settleSeconds, ["timeout"] = timeoutSeconds
            }
        }, cancellationToken).ConfigureAwait(false);
        JsonObject done;
        try
        {
            done = await settled.Task
                .WaitAsync(TimeSpan.FromSeconds(timeoutSeconds) + SettleMargin, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new PhdException("PHD2 did not report that it had settled");
        }
        if (Number(done["Status"]) is not 0)
            throw new PhdException($"PHD2 did not settle: {done["Error"]}");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_closing.IsCancellationRequested) return;
        _closing.Cancel();
        _tcp.Dispose();
    }

    private async Task<JsonObject> Ask(string method, JsonObject? parameters, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _id);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _asked[id] = answer;
        try
        {
            if (_closed.Task.IsCompleted) throw new PhdException("The connection to PHD2 has closed");
            var request = new JsonObject { ["method"] = method, ["id"] = id };
            if (parameters is not null) request["params"] = parameters;
            var bytes = Encoding.UTF8.GetBytes(request.ToJsonString() + "\r\n");
            await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                throw new PhdException("The connection to PHD2 has closed");
            }
            finally
            {
                _writing.Release();
            }
            JsonObject reply;
            try
            {
                reply = await answer.Task.WaitAsync(Answer, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new PhdException($"PHD2 did not answer {method}");
            }
            return reply["error"] is JsonObject error
                ? throw new PhdException($"PHD2: {error["message"]}")
                : reply;
        }
        finally
        {
            _asked.TryRemove(id, out _);
        }
    }

    private async Task Read()
    {
        try
        {
            using var reader = new StreamReader(_stream, Encoding.UTF8);
            while (await reader.ReadLineAsync(_closing.Token).ConfigureAwait(false) is { } line)
                Take(line);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Closed here or there.
        }
        finally
        {
            _closed.TrySetResult();
            var gone = new PhdException("The connection to PHD2 has closed");
            foreach (var waiting in _asked.Values) waiting.TrySetException(gone);
            _settled?.TrySetException(gone);
        }
    }

    private void Take(string line)
    {
        JsonObject? message;
        try
        {
            message = JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return;
        }
        if (message is null) return;
        if (message["jsonrpc"] is not null)
        {
            if (Number(message["id"]) is { } id && _asked.TryGetValue((int)id, out var waiting))
                waiting.TrySetResult(message);
            return;
        }
        switch (message["Event"]?.ToString())
        {
            case "GuideStep"
                when Number(message["RADistanceRaw"]) is { } ra && Number(message["DECDistanceRaw"]) is { } dec:
                GuideStep?.Invoke(ra, dec);
                break;
            case "SettleDone":
                _settled?.TrySetResult(message);
                break;
        }
    }

    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out double number) ? number : null;
}
