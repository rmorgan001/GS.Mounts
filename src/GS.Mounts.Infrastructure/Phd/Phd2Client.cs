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

/// <summary>What failed, where that is told apart from a request PHD2 refused.</summary>
public enum PhdFailure
{
    /// <summary>PHD2 reported that it had not settled: its time ran out, or it kept losing the star.</summary>
    NotSettled,
    /// <summary>Guiding was stopped in PHD2 while it settled: Stop or Loop was clicked there.</summary>
    GuidingStopped,
    /// <summary>PHD2 took no new picture after it was asked to loop.</summary>
    NoPicture,
    /// <summary>PHD2 looked for a star to guide on and found none.</summary>
    NoStar
}

/// <summary>PHD2 refused a request, failed to settle, or went away.</summary>
/// <param name="message">What went wrong.</param>
/// <param name="code">PHD2's own error code, when it gave one.</param>
/// <param name="unnamed">The message without the host's name or address, where it has one.</param>
/// <param name="failure">What failed, when it is one of those told apart.</param>
public sealed class PhdException(
    string message, int? code = null, string? unnamed = null, PhdFailure? failure = null) : Exception(message)
{
    /// <summary>What failed, when it is one of those told apart; else null.</summary>
    public PhdFailure? Failure { get; } = failure;

    /// <summary>
    /// Whether PHD2 had reported that the guiding asked for had begun, for a settle that failed. Before that, what
    /// PHD2 is doing says nothing of a stop.
    /// </summary>
    public bool GuidingBegan { get; init; }

    /// <summary>PHD2's own error code, when it gave one.</summary>
    public int? Code { get; } = code;

    /// <summary>The message with no host name or address in it, for a log that may be sent to others.</summary>
    public string Unnamed { get; } = unnamed ?? message;
}

/// <summary>What PHD2 says without being asked, apart from the guide steps and the end of settling.</summary>
public enum PhdEventKind
{
    /// <summary>The guide star was lost.</summary>
    StarLost,
    /// <summary>The lock position was lost.</summary>
    LockPositionLost,
    /// <summary>Guiding was stopped, by whoever did it.</summary>
    GuidingStopped,
    /// <summary>PHD2's state changed; the message is the new state.</summary>
    AppState,
    /// <summary>PHD2 has a message of its own to show.</summary>
    Alert
}

/// <summary>One thing PHD2 said without being asked.</summary>
/// <param name="Kind">What it was.</param>
/// <param name="Message">The state's name, or PHD2's own words; empty if it had none.</param>
public sealed record PhdEvent(PhdEventKind Kind, string Message);

/// <summary>
/// An event of PHD2's as it came, for the log. Every event but the guide steps is one, those that are a
/// <see cref="PhdEvent"/> too.
/// </summary>
/// <param name="Name">PHD2's name for it, such as StarLost or SettleDone.</param>
/// <param name="Details">What it holds, in PHD2's words; the name of PHD2's computer is left out.</param>
/// <param name="Status">Its Status alone, which for a lost star is the reason; empty if it has none.</param>
public sealed record PhdReport(string Name, string Details, string Status = "");

/// <summary>A picture PHD2 took while it looped, reported once it was taken.</summary>
/// <param name="Frame">PHD2's number for it, if it gave one.</param>
/// <param name="Loop">
/// The last loop asked on this connection that PHD2 had answered when it reported the picture, by the number
/// <see cref="IPhdGuide.LoopAsync"/> gives; 0 before any.
/// </param>
public sealed record PhdPicture(int? Frame, int Loop);

/// <summary>One guide frame's error, as the drift measurement uses it.</summary>
/// <param name="Timestamp">When PHD2 took it, seconds since 1970 (PHD2's Timestamp).</param>
/// <param name="RaPixels">Right ascension error in guide camera pixels.</param>
/// <param name="DecPixels">Declination error in guide camera pixels.</param>
/// <param name="Snr">The star's signal to noise ratio, if PHD2 gave it.</param>
/// <param name="StarMass">The star's brightness, if PHD2 gave it.</param>
/// <param name="Hfd">The star's half flux diameter in pixels, if PHD2 gave it.</param>
public readonly record struct PhdSample(
    double Timestamp, double RaPixels, double DecPixels, double? Snr = null, double? StarMass = null,
    double? Hfd = null);

/// <summary>
/// A connection to PHD2's event server: one JSON object a line, events and the answers to JSON-RPC requests.
/// What the charts, dithering and drift alignment need. It changes nothing in PHD2 but what a method says: the
/// guide mode of declination, looping, a guide star, guiding and stopping.
/// </summary>
public sealed class Phd2Client : IPhdGuide
{
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(10);
    // PHD2 reports the end of settling itself; this much longer and it has not.
    private static readonly TimeSpan SettleMargin = TimeSpan.FromSeconds(10);

    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly ConcurrentDictionary<int, Question> _asked = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile Settle? _settle;
    private volatile string? _version;
    private int _id;
    // The last loop PHD2 has answered. Read and written on the reading thread alone, so that the pictures are parted by
    // that answer just as PHD2 sent them.
    private int _loop;

    private sealed record Question(string Method, TaskCompletionSource<JsonObject> Answer);

    // A guide or a dither that waits for PHD2 to settle.
    private sealed class Settle
    {
        public readonly TaskCompletionSource<JsonObject> Done =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Both are set on the reading thread, before Done ends, and read after it.
        // PHD2 has reported that the guiding asked for has begun, or its settling.
        public bool Begun;
        // Guiding was stopped after that. A loop asked for here stops guiding too, and the report of that stop may come
        // late, even after the answer to the guide that follows. But the guiding before is over when the next begins,
        // so a stop reported before Begun is of the guiding before, and one after it was made in PHD2: nothing here
        // stops PHD2 while it settles. A guide step is no sign of the beginning, for the last one of the guiding
        // before may come as late.
        public bool Stopped;
    }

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

    /// <summary>A guide frame's errors with the time PHD2 took it. Raised on the reading thread.</summary>
    public event Action<PhdSample>? Sample;

    /// <summary>Something PHD2 reported by itself. Raised on the reading thread.</summary>
    public event Action<PhdEvent>? Notice;

    /// <summary>
    /// An event as PHD2 sent it, for the log. Raised on the reading thread, before anything is done about the event.
    /// </summary>
    public event Action<PhdReport>? Report;

    /// <summary>A picture PHD2 took while it looped. Raised on the reading thread.</summary>
    public event Action<PhdPicture>? Picture;

    /// <inheritdoc />
    public string? Version => _version;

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
            // A socket's own message may hold the address.
            var why = e switch
            {
                OperationCanceledException => "timed out",
                SocketException socket => socket.SocketErrorCode.ToString(),
                _ => e.GetType().Name
            };
            throw new PhdException(
                $"PHD2 at {host}:{port} did not answer: " + (e is OperationCanceledException ? "timed out" : e.Message),
                unnamed: $"PHD2 did not answer: {why}");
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

    /// <summary>How long PHD2 exposes each frame, in milliseconds.</summary>
    public async Task<double> GetExposureAsync(CancellationToken cancellationToken = default) =>
        Number((await Ask("get_exposure", null, cancellationToken).ConfigureAwait(false))["result"])
        ?? throw new PhdException("PHD2 did not say how long it exposes");

    /// <summary>Dithers and waits until PHD2 has settled.</summary>
    public Task DitherAsync(double pixels, double settlePixels, double settleSeconds, double timeoutSeconds,
        CancellationToken cancellationToken = default) =>
        Settling("dither", new JsonObject { ["amount"] = pixels, ["raOnly"] = false },
            settlePixels, settleSeconds, timeoutSeconds, cancellationToken);

    /// <summary>PHD2's state: Stopped, Selected, Calibrating, Guiding, LostLock, Paused or Looping.</summary>
    public async Task<string> GetAppStateAsync(CancellationToken cancellationToken = default) =>
        (await Ask("get_app_state", null, cancellationToken).ConfigureAwait(false))["result"]?.ToString()
        ?? throw new PhdException("PHD2 did not say what state it is in");

    /// <summary>PHD2 is connected to its camera and mount.</summary>
    public async Task<bool> GetConnectedAsync(CancellationToken cancellationToken = default) =>
        await Flag("get_connected", cancellationToken).ConfigureAwait(false);

    /// <summary>PHD2 has a calibration. It is never asked to make one.</summary>
    public async Task<bool> GetCalibratedAsync(CancellationToken cancellationToken = default) =>
        await Flag("get_calibrated", cancellationToken).ConfigureAwait(false);

    /// <summary>The guide modes of declination PHD2 has.</summary>
    public static IReadOnlyList<string> DecGuideModes { get; } = ["Off", "Auto", "North", "South"];

    /// <summary>How PHD2 guides in declination: Off, Auto, North or South.</summary>
    public async Task<string> GetDecGuideModeAsync(CancellationToken cancellationToken = default) =>
        (await Ask("get_dec_guide_mode", null, cancellationToken).ConfigureAwait(false))["result"]?.ToString() is
            { } mode && DecGuideModes.Contains(mode)
            ? mode
            : throw new PhdException("PHD2 did not say how it guides in declination");

    /// <summary>Sets how PHD2 guides in declination. Nothing else of PHD2's settings is changed.</summary>
    public async Task SetDecGuideModeAsync(string mode, CancellationToken cancellationToken = default)
    {
        if (!DecGuideModes.Contains(mode)) throw new PhdException($"{mode} is not a guide mode of declination");
        await Ask("set_dec_guide_mode", new JsonArray(mode), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Starts exposures, without guiding. Gives the number that pictures reported after it carry.</summary>
    public async Task<int> LoopAsync(CancellationToken cancellationToken = default) =>
        (int)Number((await Ask("loop", null, cancellationToken).ConfigureAwait(false))["id"])!.Value;

    /// <summary>Picks a guide star from the frames PHD2 is taking, and says where it is, in pixels.</summary>
    public async Task<(double X, double Y)> FindStarAsync(CancellationToken cancellationToken = default)
    {
        JsonObject answer;
        try
        {
            answer = await Ask("find_star", null, cancellationToken).ConfigureAwait(false);
        }
        // PHD2's own codes are above 0. Those below are JSON-RPC's, of a request that was not carried out.
        catch (PhdException e) when (e.Code > 0)
        {
            throw new PhdException(e.Message, e.Code, e.Unnamed, PhdFailure.NoStar);
        }
        return answer["result"] is JsonArray { Count: 2 } at && Number(at[0]) is { } x && Number(at[1]) is { } y
            ? (x, y)
            : throw new PhdException("PHD2 found no star to guide on", failure: PhdFailure.NoStar);
    }

    /// <summary>Starts guiding on the selected star without calibrating, and waits until PHD2 has settled.</summary>
    public Task GuideAsync(double settlePixels, double settleSeconds, double timeoutSeconds,
        CancellationToken cancellationToken = default) =>
        Settling("guide", new JsonObject { ["recalibrate"] = false },
            settlePixels, settleSeconds, timeoutSeconds, cancellationToken);

    /// <summary>Stops guiding and exposures.</summary>
    public Task StopCaptureAsync(CancellationToken cancellationToken = default) =>
        Ask("stop_capture", null, cancellationToken);

    // A method whose end is PHD2 saying it has settled.
    private async Task Settling(string method, JsonObject parameters, double settlePixels, double settleSeconds,
        double timeoutSeconds, CancellationToken cancellationToken)
    {
        var settle = new Settle();
        _settle = settle;
        parameters["settle"] = new JsonObject
        {
            ["pixels"] = settlePixels, ["time"] = settleSeconds, ["timeout"] = timeoutSeconds
        };
        await Ask(method, parameters, cancellationToken).ConfigureAwait(false);
        JsonObject done;
        try
        {
            done = await settle.Done.Task
                .WaitAsync(TimeSpan.FromSeconds(timeoutSeconds) + SettleMargin, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new PhdException("PHD2 did not report that it had settled");
        }
        if (Number(done["Status"]) is 0) return;
        var error = done["Error"]?.ToString();
        // PHD2's words are the second sign only, for a PHD2 that says it has not settled before it says that guiding
        // stopped: they may be in the language PHD2 is used in.
        var stopped = settle.Stopped || string.Equals(error, "Guiding stopped", StringComparison.OrdinalIgnoreCase);
        throw new PhdException($"PHD2 did not settle: {error}",
            failure: stopped ? PhdFailure.GuidingStopped : PhdFailure.NotSettled) { GuidingBegan = settle.Begun };
    }

    private async Task<bool> Flag(string method, CancellationToken cancellationToken) =>
        (await Ask(method, null, cancellationToken).ConfigureAwait(false))["result"] is JsonValue value
        && value.TryGetValue(out bool flag)
            ? flag
            : throw new PhdException($"PHD2 did not answer {method} with yes or no");

    /// <inheritdoc />
    public void Dispose()
    {
        if (_closing.IsCancellationRequested) return;
        _closing.Cancel();
        _tcp.Dispose();
    }

    private async Task<JsonObject> Ask(string method, JsonNode? parameters, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _id);
        var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _asked[id] = new Question(method, answer);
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
                ? throw new PhdException($"PHD2: {error["message"]}", (int?)Number(error["code"]))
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
            foreach (var waiting in _asked.Values) waiting.Answer.TrySetException(gone);
            _settle?.Done.TrySetException(gone);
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
            {
                if (waiting.Method == "loop" && message["error"] is null) _loop = (int)id;
                waiting.Answer.TrySetResult(message);
            }
            return;
        }
        var name = message["Event"]?.ToString();
        // Kept before it is reported: whoever begins to listen as it comes has it one way or the other.
        if (name == "Version") _version = $"{message["PHDVersion"]}{message["PHDSubver"]}".ReplaceLineEndings(" ");
        if (name is not (null or "GuideStep")) Report?.Invoke(new PhdReport(
            name, Details(message), message["Status"]?.ToString().ReplaceLineEndings(" ") ?? ""));
        switch (name)
        {
            case "GuideStep"
                when Number(message["RADistanceRaw"]) is { } ra && Number(message["DECDistanceRaw"]) is { } dec:
                GuideStep?.Invoke(ra, dec);
                Sample?.Invoke(new PhdSample(
                    Number(message["Timestamp"]) ?? double.NaN, ra, dec,
                    Number(message["SNR"]), Number(message["StarMass"]), Number(message["HFD"])));
                break;
            case "LoopingExposures":
                Picture?.Invoke(new PhdPicture((int?)Number(message["Frame"]), _loop));
                break;
            case "StarLost":
                Notice?.Invoke(new PhdEvent(PhdEventKind.StarLost, message["Status"]?.ToString() ?? ""));
                break;
            case "LockPositionLost":
                Notice?.Invoke(new PhdEvent(PhdEventKind.LockPositionLost, ""));
                break;
            case "StartGuiding" or "SettleBegin":
                if (_settle is { } begun) begun.Begun = true;
                break;
            case "GuidingStopped":
                if (_settle is { Begun: true } settling) settling.Stopped = true;
                Notice?.Invoke(new PhdEvent(PhdEventKind.GuidingStopped, ""));
                break;
            case "AppState":
                Notice?.Invoke(new PhdEvent(PhdEventKind.AppState, message["State"]?.ToString() ?? ""));
                break;
            case "Alert":
                Notice?.Invoke(new PhdEvent(PhdEventKind.Alert, message["Msg"]?.ToString() ?? ""));
                break;
            case "SettleDone":
                _settle?.Done.TrySetResult(message);
                break;
        }
    }

    // What an event holds, as it came, on one line. Host is the name of PHD2's computer.
    private static string Details(JsonObject message) => string.Join(", ", message
        .Where(field => field.Key is not ("Event" or "Timestamp" or "Host" or "Inst"))
        .Select(field => $"{field.Key} {field.Value?.ToString().ReplaceLineEndings(" ")}"));

    private static double? Number(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out double number) ? number : null;
}
