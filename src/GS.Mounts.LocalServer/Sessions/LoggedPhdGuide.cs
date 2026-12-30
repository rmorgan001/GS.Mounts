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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Phd;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>
/// A connection to PHD2 that writes to the log every call made through it, as it is sent and as it is answered, and
/// what PHD2 reports by itself. It changes nothing: each call, answer, error and event is passed on as it is. The
/// log can be sent to others, so no line names the computer PHD2 is on.
/// </summary>
internal sealed class LoggedPhdGuide : IPhdGuide
{
    // PHD2 reports these again and again while they last, and a lost star once a frame. A stage may be left paused for
    // a lost star for hours, so a star that stays lost is said less often after the first while.
    private static readonly TimeSpan BetweenProgress = TimeSpan.FromSeconds(5), BetweenLosses = TimeSpan.FromSeconds(1),
        LostForLong = TimeSpan.FromMinutes(1), BetweenLaterLosses = TimeSpan.FromSeconds(10);

    // PHD2's reasons for a lost star that are told apart. Any more share a key, so that a text that is another at each
    // frame is held back all the same. No reason is that key: PhdReport's status is on one line.
    private const int MostReasons = 16;
    private const string OtherReasons = "\n";

    private readonly IPhdGuide _guide;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly Lock _gate = new();

    // Everything below is guarded by _gate, but the last call asked.
    private readonly Dictionary<string, Said> _progress = [];
    // By the reason PHD2 gave, so that a star lost for another is said at once, and two that take turns are each held
    // back.
    private readonly Dictionary<string, Said> _losses = [];
    // When the run of lost stars that no guide step has broken began.
    private long? _losingSince;
    // What was last asked that starts or stops PHD2's exposures or guiding.
    private (string Call, long At)? _started;
    private PhdSample? _frame;
    private string? _state;
    private bool _looping, _disposed;
    private volatile string _lastStep = "connect";

    // When a line was last written, how many reports have been held back since, and what the last of them said.
    private readonly record struct Said(long At, int Unsaid = 0, string Last = "");

    private LoggedPhdGuide(IPhdGuide guide, TimeProvider time, Action<string> log, long sent)
    {
        (_guide, _time, _log) = (guide, time, log);
        // Held, so that nothing PHD2 reports is written before the line that says it is connected.
        lock (_gate)
        {
            guide.Report += Reported;
            guide.Sample += Framed;
            // A version not told yet is reported in a line of its own when it is.
            var version = guide.Version is { Length: > 0 } told ? $", version {told}" : "";
            log($"PHD2 connected{version}, after {Seconds(time.GetElapsedTime(sent))}");
        }
        _ = guide.Closed.ContinueWith(_ =>
        {
            lock (_gate)
                if (!_disposed) _log("the connection to PHD2 closed");
        }, TaskScheduler.Default);
    }

    /// <summary>Connects, and logs that too.</summary>
    public static async Task<LoggedPhdGuide> Connect(
        Func<DriftSettings, CancellationToken, Task<IPhdGuide>> connect, DriftSettings settings, TimeProvider time,
        Action<string> log, CancellationToken token)
    {
        // The port as MountSession works it out.
        log($"connecting to PHD2 instance {settings.Phd2Instance}, port {4400 + settings.Phd2Instance - 1}, on "
            + (IsHere(settings.Phd2Host) ? "this computer" : "a computer not known to be this one"));
        var sent = time.GetTimestamp();
        try
        {
            return new LoggedPhdGuide(await connect(settings, token).ConfigureAwait(false), time, log, sent);
        }
        catch (Exception e)
        {
            log($"PHD2 did not connect: {Reason(e)}, after {Seconds(time.GetElapsedTime(sent))}");
            throw;
        }
    }

    /// <summary>
    /// What was last begun: the call last made, connect before any, or the wait last named by
    /// <see cref="WaitsFor"/>.
    /// </summary>
    public string LastStep => _lastStep;

    /// <summary>Has <see cref="LastStep"/> name a wait for something PHD2 is to report, until the next call.</summary>
    public void WaitsFor(string what) => _lastStep = $"waiting for {what}";

    /// <summary>
    /// Why something failed, for the log. An error that is not the connection's own is only named: what it says may
    /// hold the name of a computer.
    /// </summary>
    public static string Reason(Exception e) => e switch
    {
        PhdException phd => $"{nameof(PhdException)}{(phd.Code is { } code ? $", code {code}" : "")}, {phd.Unnamed}",
        OperationCanceledException => "given up here",
        _ => e.GetType().Name
    };

    /// <summary>A length of time as the lines give it.</summary>
    public static string Seconds(TimeSpan time) => FormattableString.Invariant($"{time.TotalSeconds:0.0##} s");

    /// <summary>How good the star was in a frame, as far as PHD2 said; empty if it did not.</summary>
    public static string Quality(PhdSample frame) => string.Join(", ", new[]
    {
        frame.Snr is { } snr ? FormattableString.Invariant($"SNR {snr:0.0}") : null,
        frame.StarMass is { } mass ? FormattableString.Invariant($"mass {mass:0}") : null,
        frame.Hfd is { } hfd ? FormattableString.Invariant($"HFD {hfd:0.00}") : null
    }.Where(part => part is not null));

    /// <inheritdoc />
    public event Action<PhdSample>? Sample
    {
        add => _guide.Sample += value;
        remove => _guide.Sample -= value;
    }

    /// <inheritdoc />
    public event Action<PhdEvent>? Notice
    {
        add => _guide.Notice += value;
        remove => _guide.Notice -= value;
    }

    /// <inheritdoc />
    public event Action<PhdReport>? Report
    {
        add => _guide.Report += value;
        remove => _guide.Report -= value;
    }

    /// <inheritdoc />
    public event Action<PhdPicture>? Picture
    {
        add => _guide.Picture += value;
        remove => _guide.Picture -= value;
    }

    /// <inheritdoc />
    public string? Version => _guide.Version;

    /// <inheritdoc />
    public Task Closed => _guide.Closed;

    /// <inheritdoc />
    public Task<double> GetPixelScaleAsync(CancellationToken cancellationToken = default) => Told(
        "get_pixel_scale", "", () => _guide.GetPixelScaleAsync(cancellationToken),
        scale => FormattableString.Invariant($"{scale:0.000} arcsec"));

    /// <inheritdoc />
    public Task<double> GetExposureAsync(CancellationToken cancellationToken = default) => Told(
        "get_exposure", "", () => _guide.GetExposureAsync(cancellationToken),
        exposure => FormattableString.Invariant($"{exposure:0.###} ms"));

    /// <inheritdoc />
    public Task<string> GetAppStateAsync(CancellationToken cancellationToken = default) =>
        Told("get_app_state", "", () => _guide.GetAppStateAsync(cancellationToken), state => state);

    /// <inheritdoc />
    public Task<bool> GetConnectedAsync(CancellationToken cancellationToken = default) =>
        Told("get_connected", "", () => _guide.GetConnectedAsync(cancellationToken), YesNo);

    /// <inheritdoc />
    public Task<bool> GetCalibratedAsync(CancellationToken cancellationToken = default) =>
        Told("get_calibrated", "", () => _guide.GetCalibratedAsync(cancellationToken), YesNo);

    /// <summary>
    /// Whether PHD2 has a calibration, and then its state, with no line in the log: for asking again and again. Whoever
    /// asks logs what has changed.
    /// </summary>
    public async Task<(bool Calibrated, string State)> LookAtCalibration(CancellationToken cancellationToken)
    {
        _lastStep = "get_calibrated";
        var calibrated = await _guide.GetCalibratedAsync(cancellationToken).ConfigureAwait(false);
        _lastStep = "get_app_state";
        return (calibrated, await _guide.GetAppStateAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc />
    public Task<string> GetDecGuideModeAsync(CancellationToken cancellationToken = default) =>
        Told("get_dec_guide_mode", "", () => _guide.GetDecGuideModeAsync(cancellationToken), mode => mode);

    /// <inheritdoc />
    public Task SetDecGuideModeAsync(string mode, CancellationToken cancellationToken = default) =>
        Told("set_dec_guide_mode", $" {mode}", () => _guide.SetDecGuideModeAsync(mode, cancellationToken));

    /// <inheritdoc />
    public Task<int> LoopAsync(CancellationToken cancellationToken = default) =>
        Told("loop", "", () => _guide.LoopAsync(cancellationToken), _ => "ok", starts: true);

    /// <inheritdoc />
    public Task<(double X, double Y)> FindStarAsync(CancellationToken cancellationToken = default) => Told(
        "find_star", "", () => _guide.FindStarAsync(cancellationToken),
        star => FormattableString.Invariant($"star at {star.X:0.00}, {star.Y:0.00}"));

    /// <inheritdoc />
    public Task GuideAsync(double settlePixels, double settleSeconds, double timeoutSeconds,
        CancellationToken cancellationToken = default) => Told(
        "guide",
        FormattableString.Invariant(
            $", settle within {settlePixels} px for {settleSeconds} s, at most {timeoutSeconds} s"),
        () => _guide.GuideAsync(settlePixels, settleSeconds, timeoutSeconds, cancellationToken), "settled",
        starts: true);

    /// <inheritdoc />
    public Task StopCaptureAsync(CancellationToken cancellationToken = default) =>
        Told("stop_capture", "", () => _guide.StopCaptureAsync(cancellationToken), starts: true);

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            SayHeldLosses();
            _disposed = true;
        }
        _guide.Report -= Reported;
        _guide.Sample -= Framed;
        _guide.Dispose();
    }

    private Task Told(string call, string with, Func<Task> ask, string answer = "ok", bool starts = false) =>
        Told(call, with, async () =>
        {
            await ask().ConfigureAwait(false);
            return true;
        }, _ => answer, starts);

    private async Task<T> Told<T>(
        string call, string with, Func<Task<T>> ask, Func<T, string> answer, bool starts = false)
    {
        var sent = _time.GetTimestamp();
        _lastStep = call;
        if (starts)
            lock (_gate) (_started, _looping) = ((call, sent), false);
        _log($"to PHD2: {call}{with}");
        try
        {
            var got = await ask().ConfigureAwait(false);
            _log($"PHD2 answered {call}: {answer(got)}, after {Seconds(_time.GetElapsedTime(sent))}");
            return got;
        }
        catch (Exception e)
        {
            _log($"PHD2 failed {call}: {Reason(e)}, after {Seconds(_time.GetElapsedTime(sent))}");
            throw;
        }
    }

    private void Framed(PhdSample frame)
    {
        lock (_gate) (_frame, _losingSince) = (frame, null);
    }

    private void Reported(PhdReport report)
    {
        lock (_gate)
        {
            if (_disposed) return;
            var more = "";
            switch (report.Name)
            {
                case "LoopingExposures":
                    // One comes with each frame: the first says that looping has started.
                    if (_looping) return;
                    _looping = true;
                    more = Asked();
                    break;
                case "LoopingExposuresStopped" or "GuidingStopped":
                    _looping = false;
                    more = Asked();
                    break;
                case "StartGuiding":
                    _looping = false;
                    break;
                case "AppState":
                    if (_state == report.Details) return;
                    _state = report.Details;
                    more = Asked();
                    break;
                case "Settling" or "Calibrating":
                    if (TooSoon(_progress, report.Name, BetweenProgress, report, ref more)) return;
                    more += Star();
                    break;
                case "StarLost":
                    var now = _time.GetTimestamp();
                    _losingSince ??= now;
                    var between = _time.GetElapsedTime(_losingSince.Value, now) < LostForLong
                        ? BetweenLosses
                        : BetweenLaterLosses;
                    var reason = _losses.ContainsKey(report.Status) || _losses.Count < MostReasons
                        ? report.Status
                        : OtherReasons;
                    if (TooSoon(_losses, reason, between, report, ref more)) return;
                    break;
                case "SettleDone":
                    SayHeldLosses();
                    more = Star();
                    break;
            }
            _log($"PHD2 reports {report.Name}{(report.Details.Length > 0 ? ": " + report.Details : "")}{more}");
        }
    }

    // Tells a stop or a start made in PHD2 itself from one asked for here. Called with _gate held.
    private string Asked() => _started is { } last
        ? $" (last asked here: {last.Call}, {Seconds(_time.GetElapsedTime(last.At))} before)"
        : " (nothing of the kind asked on this connection)";

    // The star as the last guide step had it. Called with _gate held.
    private string Star() => _frame is { } frame && Quality(frame) is { Length: > 0 } quality
        ? $" (last guide step: {quality})"
        : "";

    // The lost stars held back that no later line has counted. Called with _gate held.
    private void SayHeldLosses()
    {
        foreach (var (reason, held) in _losses.ToArray())
        {
            if (held.Unsaid == 0) continue;
            _log($"PHD2 reports StarLost: {held.Unsaid} more since the last line, the last: {held.Last}");
            _losses[reason] = new Said(held.At);
        }
    }

    // Called with _gate held.
    private bool TooSoon(
        Dictionary<string, Said> said, string key, TimeSpan between, PhdReport report, ref string more)
    {
        var now = _time.GetTimestamp();
        if (said.TryGetValue(key, out var last))
        {
            if (_time.GetElapsedTime(last.At, now) < between)
            {
                said[key] = last with { Unsaid = last.Unsaid + 1, Last = report.Details };
                return true;
            }
            if (last.Unsaid > 0) more = $" ({last.Unsaid} more since the last line)";
        }
        said[key] = new Said(now);
        return false;
    }

    private static string YesNo(bool yes) => yes ? "yes" : "no";

    private static bool IsHere(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
}
