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
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Updates;
using NuGet.Versioning;

namespace GS.Mounts.Infrastructure.Updates;

/// <summary>
/// Asks GitHub, at most once a day, whether a newer release exists (docs/specs/update-check.md). It never downloads
/// or installs anything, never shows an error, and writes nothing but its cache file.
/// </summary>
public sealed class UpdateChecker : IUpdates, IDisposable
{
    /// <summary>Where the releases are.</summary>
    public const string Endpoint = "https://api.github.com/repos/rmorgan001/GS.Mounts/releases?per_page=10";

    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);
    // A day's tick, which falls a few seconds before a day has passed since the check it follows, still asks.
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string CacheName = "update-check.json";

    private sealed class Cache
    {
        public DateTimeOffset? LastChecked { get; set; }
        public string? ETag { get; set; }
        public List<UpdateRelease> Releases { get; set; } = [];
        public string? Skipped { get; set; }
    }

    private readonly HttpClient _http;
    private readonly Func<UpdateSettings> _settings;
    private readonly string _running;
    private readonly SemanticVersion? _runningVersion;
    private readonly bool _developer;
    private readonly string? _folder;
    private readonly TimeProvider _clock;
    private readonly Action<string> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Cache _cache = new();
    private Task? _loop;

    /// <summary>Makes the checker; nothing is asked until <see cref="CheckAsync"/> or <see cref="Start"/>.</summary>
    /// <param name="http">The client, which the caller owns.</param>
    /// <param name="settings">The settings as they stand.</param>
    /// <param name="running">The running version: its informational version, build metadata allowed.</param>
    /// <param name="developer">A developer build: Debug, or with a debugger attached. It never checks.</param>
    /// <param name="folder">Where the cache file is kept; null keeps it in memory only.</param>
    /// <param name="clock">The time.</param>
    /// <param name="log">Takes a line for the session log.</param>
    private readonly IMonitor? _monitor;

    public UpdateChecker(
        HttpClient http, Func<UpdateSettings> settings, string running, bool developer, string? folder, TimeProvider clock,
        Action<string> log, IMonitor? monitor = null)
    {
        _monitor = monitor;
        _http = http;
        _settings = settings;
        _running = running.Split('+')[0];
        _runningVersion = SemanticVersion.TryParse(_running, out var parsed) ? parsed : null;
        _developer = developer || _runningVersion is null || _running.EndsWith("-dev", StringComparison.OrdinalIgnoreCase);
        _folder = folder;
        _clock = clock;
        _log = log;
        Load();
        State.Running = _running;
        State.DeveloperBuild = _developer;
        State.Skipped = _cache.Skipped;
        State.LastChecked = _cache.LastChecked;
        Recompute(setResult: false);
    }

    /// <inheritdoc />
    public UpdateState State { get; } = new();

    /// <inheritdoc />
    public Task CheckNowAsync() => CheckAsync(force: true);

    /// <summary>After 30 seconds checks if a day has passed since the last check, then again every 24 hours.</summary>
    public void Start()
    {
        if (_loop is not null) return;
        var token = _stop.Token;
        // Both counted from now, not from when the task below gets to run.
        var timer = new PeriodicTimer(Day, _clock);
        var wait = Task.Delay(StartDelay, _clock, token);
        _loop = Task.Run(async () =>
        {
            try
            {
                using (timer)
                {
                    await wait.ConfigureAwait(false);
                    await CheckAsync(false, token).ConfigureAwait(false);
                    while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                        await CheckAsync(false, token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    /// <summary>Asks, unless it is off, a developer build, or asked less than a day ago and not <paramref name="force"/>d.</summary>
    /// <param name="force">Ignores the once-a-day limit.</param>
    /// <param name="token">Ends the wait.</param>
    public async Task CheckAsync(bool force, CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            State.Enabled = _settings().CheckDaily && !_developer;
            if (!State.Enabled)
            {
                State.Available = null;
                State.Raise();
                return;
            }
            var now = _clock.GetUtcNow();
            if (!force && _cache.LastChecked is { } last && now - last < Day - Tolerance)
            {
                Recompute(setResult: true);
                State.Raise();
                return;
            }
            await Ask(now, token).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Skip()
    {
        if (State.Available is not { } available) return;
        UiLog.Write(_monitor, 0, "SkipUpdate", available.Version);
        _cache.Skipped = available.Version;
        State.Skipped = available.Version;
        Save();
        Recompute(setResult: true);
        State.Raise();
    }

    /// <inheritdoc />
    public void ClearSkip()
    {
        UiLog.Write(_monitor, 0, "ClearSkippedUpdate");
        _cache.Skipped = null;
        State.Skipped = null;
        Save();
        Recompute(setResult: true);
        State.Raise();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        _stop.Dispose();
        _gate.Dispose();
    }

    private async Task Ask(DateTimeOffset now, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Timeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("GS.Mounts", _running));
        if (_cache.ETag is { Length: > 0 } etag && EntityTagHeaderValue.TryParse(etag, out var tag))
            request.Headers.IfNoneMatch.Add(tag);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            Failed("timeout", watch, null);
            return;
        }
        catch (HttpRequestException ex)
        {
            Failed(ex.Message, watch, null);
            return;
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                _cache.LastChecked = now;
            }
            else if (response.StatusCode == HttpStatusCode.OK)
            {
                try
                {
                    var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    _cache.Releases = Parse(json);
                    _cache.ETag = response.Headers.ETag?.ToString();
                    _cache.LastChecked = now;
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
                {
                    Failed("bad answer", watch, response);
                    return;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    Failed("timeout", watch, response);
                    return;
                }
            }
            else
            {
                Failed(((int)response.StatusCode).ToString(), watch, response);
                return;
            }

            State.LastChecked = _cache.LastChecked;
            Save();
            Recompute(setResult: true);
            _log($"Update check: {State.LastResult}, HTTP {(int)response.StatusCode}, {watch.ElapsedMilliseconds} ms{Remaining(response)}");
            State.Raise();
        }
    }

    private void Failed(string why, Stopwatch watch, HttpResponseMessage? response)
    {
        // Whatever was cached is still shown.
        Recompute(setResult: false);
        State.LastResult = $"Failed: {why}";
        (State.Outcome, State.Detail) = (UpdateOutcome.Failed, why);
        _log($"Update check: {State.LastResult}, {watch.ElapsedMilliseconds} ms{(response is null ? "" : Remaining(response))}");
        State.Raise();
    }

    private static string Remaining(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) ? $", rate limit remaining {values.First()}" : "";

    private List<UpdateRelease> Parse(string json)
    {
        var releases = new List<UpdateRelease>();
        using var document = JsonDocument.Parse(json);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var tag = item.GetProperty("tag_name").GetString() ?? "";
            var text = tag.Length > 0 && (tag[0] == 'v' || tag[0] == 'V') ? tag[1..] : tag;
            if (!SemanticVersion.TryParse(text, out var version))
            {
                _log($"Update check: the release tag '{tag}' is not a version and is ignored");
                continue;
            }
            DateTimeOffset? published = item.TryGetProperty("published_at", out var at) && at.TryGetDateTimeOffset(out var when)
                ? when : null;
            string? installer = null;
            if (item.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                installer = assets.EnumerateArray()
                    .Select(a => a.TryGetProperty("name", out var n) ? n.GetString() : null)
                    .FirstOrDefault(n => n is not null && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            releases.Add(new UpdateRelease(
                tag, version.ToNormalizedString(),
                (item.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) || version.IsPrerelease,
                published,
                item.TryGetProperty("html_url", out var url) ? url.GetString() ?? "" : "",
                item.TryGetProperty("name", out var name) ? name.GetString() ?? tag : tag,
                item.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString() ?? "" : "",
                installer));
        }
        return releases;
    }

    // Works out what is available from the cached releases, the settings and the skipped version.
    private void Recompute(bool setResult)
    {
        State.Enabled = _settings().CheckDaily && !_developer;
        UpdateRelease? available = null;
        var result = State.LastResult;
        var (outcome, detail) = (State.Outcome, State.Detail);
        if (State.Enabled && _runningVersion is not null)
        {
            var include = _settings().IncludePreReleases;
            var newest = _cache.Releases
                .Where(r => include || !r.IsPreRelease)
                .Select(r => (Release: r, Version: SemanticVersion.Parse(r.Version)))
                .OrderByDescending(r => r.Version, VersionComparer.VersionRelease)
                .FirstOrDefault();
            if (newest.Release is not null && VersionComparer.VersionRelease.Compare(newest.Version, _runningVersion) > 0)
            {
                var skipped = _cache.Skipped is { } s && SemanticVersion.TryParse(s, out var sv) ? sv : null;
                if (skipped is not null && VersionComparer.VersionRelease.Compare(newest.Version, skipped) <= 0)
                    (result, outcome, detail) = ($"{newest.Release.Version} skipped", UpdateOutcome.Skipped, newest.Release.Version);
                else
                {
                    available = newest.Release;
                    (result, outcome, detail) = ($"{newest.Release.Version} available", UpdateOutcome.Available, newest.Release.Version);
                }
            }
            else (result, outcome, detail) = ("Up to date", UpdateOutcome.UpToDate, "");
        }
        State.Available = available;
        if (setResult) (State.LastResult, State.Outcome, State.Detail) = (result, outcome, detail);
    }

    private void Load()
    {
        if (_folder is null) return;
        try
        {
            var path = Path.Combine(_folder, CacheName);
            if (File.Exists(path))
                _cache = JsonSerializer.Deserialize<Cache>(File.ReadAllText(path)) ?? new Cache();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _cache = new Cache();
        }
    }

    // Written whole to a temporary file and moved over the old one, so a cut-off write never leaves half a file.
    private void Save()
    {
        if (_folder is null) return;
        try
        {
            Directory.CreateDirectory(_folder);
            var path = Path.Combine(_folder, CacheName);
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_cache));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"Update check: the cache could not be saved ({ex.Message})");
        }
    }
}
