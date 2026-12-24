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
using System.Text.RegularExpressions;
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
    public const string Endpoint = "https://api.github.com/repos/" + UpdateRelease.Repository + "/releases?per_page=100";

    private static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Day = TimeSpan.FromHours(24);
    // How often it looks whether a day has passed.
    private static readonly TimeSpan Look = TimeSpan.FromHours(1);
    // A tick which falls a few seconds before a day has passed since the check it follows still asks.
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const string CacheName = "update-check.json";
    // Far more than a hundred releases need, and little enough to hold.
    private const int MostAnswer = 5_000_000, MostNotes = 20_000, MostName = 200;
    // A thousand releases, a hundred to the page, and no more moves of the address than GitHub would ever make.
    private const int MostPages = 10, MostRedirects = 5;

    // Where an answer says the next hundred releases are: <address>; rel="next".
    private static readonly Regex NextPage = new(
        """<([^<>]+)>\s*;\s*rel\s*=\s*"?next"?(?=\s*(,|;|\z))""", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// The client the checker asks with. It follows no redirect itself: the checker follows those that stay with
    /// GitHub, which a client that followed them all would not let it see.
    /// </summary>
    public static HttpClient NewClient() => new(new SocketsHttpHandler { AllowAutoRedirect = false });

    // A tag that is a version: three or four numbers, with an optional leading v, pre-release label and metadata, and
    // nothing round it. NuGet's own reading alone also takes "2026", "1.2" and a tag with spaces round it.
    private static readonly Regex VersionTag = new(
        @"\A[vV]?[0-9]+\.[0-9]+\.[0-9]+(\.[0-9]+)?(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?\z", RegexOptions.CultureInvariant);

    private sealed class Cache
    {
        public DateTimeOffset? LastChecked { get; set; }
        // When GitHub last answered, whatever it said.
        public DateTimeOffset? LastAsked { get; set; }
        public string? ETag { get; set; }
        public List<UpdateRelease> Releases { get; set; } = [];
        // The version skipped last, which is all that earlier versions wrote and read.
        public string? Skipped { get; set; }
        // Every version skipped: each hides itself and no other.
        public List<string>? SkippedVersions { get; set; }
    }

    private readonly HttpClient _http;
    private readonly Func<UpdateSettings> _settings;
    private readonly string _running;
    private readonly NuGetVersion? _runningVersion;
    private readonly bool _developer;
    private readonly string? _folder;
    private readonly TimeProvider _clock;
    private readonly Action<string> _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private Cache _cache = new();
    private Task? _loop;
    private UpdateSettings? _followed;
    private volatile bool _disposed;

    /// <summary>Makes the checker; nothing is asked until <see cref="CheckAsync"/> or <see cref="Start"/>.</summary>
    /// <param name="http">The client, which the caller owns: one from <see cref="NewClient"/>.</param>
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
        // NuGet's own reading, which takes 0.1.04 and 1.2.3.4 as releases here have been numbered, of what has the
        // form of a release's tag without the v: alone it also reads "2026" and "1.2", which would be asked about
        // and found up to date for ever, and a version with a space round it, which cannot be sent as the User-Agent.
        _runningVersion = VersionTag.IsMatch(_running) && NuGetVersion.TryParse(_running, out var parsed) ? parsed : null;
        _developer = developer || _running.EndsWith("-dev", StringComparison.OrdinalIgnoreCase);
        _folder = folder;
        _clock = clock;
        _log = log;
        Load();
        _followed = settings();
        if (_runningVersion is null)
            log($"Update check: the running version '{_running}' is not a version, so releases cannot be compared with it");
        State.Running = _running;
        State.DeveloperBuild = _developer;
        State.Skipped = SkippedText();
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
        var timer = new PeriodicTimer(Look, _clock);
        var wait = Task.Delay(StartDelay, _clock, token);
        _loop = Task.Run(async () =>
        {
            try
            {
                using (timer)
                {
                    await wait.ConfigureAwait(false);
                    await Safely(() => CheckAsync(false, token)).ConfigureAwait(false);
                    while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                        await Safely(() => Due(_clock.GetUtcNow()) ? CheckAsync(false, token) : Task.CompletedTask)
                            .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    // Nothing that goes wrong in one check ends the checks.
    private async Task Safely(Func<Task> check)
    {
        try
        {
            await check().ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _log($"Update check: failed ({e.Message})");
        }
    }

    // A day since GitHub last answered. A time in the future, left by a clock that was ahead, counts for nothing.
    private bool Due(DateTimeOffset now)
    {
        if (!_settings().CheckDaily || _developer || _runningVersion is null) return false;
        if ((_cache.LastAsked ?? _cache.LastChecked) is not { } last) return true;
        var age = now - last;
        return age < -Tolerance || age >= Day - Tolerance;
    }

    /// <summary>Asks, unless it is off, a developer build, or asked less than a day ago and not <paramref name="force"/>d.</summary>
    /// <param name="force">Ignores the once-a-day limit.</param>
    /// <param name="token">Ends the wait.</param>
    public async Task CheckAsync(bool force, CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            State.Enabled = _settings().CheckDaily && !_developer && _runningVersion is not null;
            if (!State.Enabled)
            {
                State.Available = null;
                State.Raise();
                return;
            }
            var now = _clock.GetUtcNow();
            if (!force && !Due(now))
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

    /// <summary>Follows a change of the update settings at once. Any other change of settings does nothing.</summary>
    public Task SettingsChangedAsync()
    {
        if (_disposed) return Task.CompletedTask;
        var settings = _settings();
        if (settings == _followed) return Task.CompletedTask;
        _followed = settings;
        return CheckAsync(force: false);
    }

    /// <inheritdoc />
    public void Skip()
    {
        if (State.Available is not { } available) return;
        UiLog.Write(_monitor, 0, "SkipUpdate", available.Version);
        _cache.Skipped = available.Version;
        _cache.SkippedVersions ??= [];
        if (!_cache.SkippedVersions.Contains(available.Version)) _cache.SkippedVersions.Add(available.Version);
        State.Skipped = SkippedText();
        Save();
        Recompute(setResult: true);
        State.Raise();
    }

    /// <inheritdoc />
    public void ClearSkip()
    {
        UiLog.Write(_monitor, 0, "ClearSkippedUpdate");
        _cache.Skipped = null;
        _cache.SkippedVersions = null;
        State.Skipped = null;
        Save();
        Recompute(setResult: true);
        State.Raise();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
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
        var asked = _cache.LastAsked;
        var releases = new List<UpdateRelease>();
        string? etag = null;
        var address = new Uri(Endpoint);
        // Of the last answer, for the log.
        var (status, remaining) = (0, "");
        // A page at a time, the newest hundred first, for as long as GitHub says there is another.
        for (var page = 1;; page++)
        {
            HttpResponseMessage response;
            try
            {
                response = await Get(address, first: page == 1, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                // Not reached, though an earlier page was: it is tried again at the next look.
                _cache.LastAsked = asked;
                Failed("timeout", watch, null);
                return;
            }
            catch (HttpRequestException ex)
            {
                _cache.LastAsked = asked;
                Failed(ex.Message, watch, null);
                return;
            }

            using (response)
            {
                _cache.LastAsked = now;
                (status, remaining) = ((int)response.StatusCode, Remaining(response));
                if (page == 1 && response.StatusCode == HttpStatusCode.NotModified)
                {
                    _cache.LastChecked = now;
                    break;
                }
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    // To somewhere that is not GitHub, or one move after another: not followed.
                    Failed("redirected to another address", watch, response);
                    return;
                }
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    Failed(((int)response.StatusCode).ToString(), watch, response);
                    return;
                }
                try
                {
                    await response.Content.LoadIntoBufferAsync(MostAnswer, timeout.Token).ConfigureAwait(false);
                    var json = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                    releases.AddRange(Parse(json));
                    if (page == 1) etag = response.Headers.ETag?.ToString();
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or HttpRequestException
                                               or IOException)
                {
                    Failed("bad answer", watch, response);
                    return;
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    Failed("timeout", watch, response);
                    return;
                }

                if (!Next(response, out var next))
                {
                    Failed("the next page is at another address", watch, response);
                    return;
                }
                if (next is null || page == MostPages)
                {
                    if (next is not null) _log($"Update check: more than {MostPages} pages of releases; the rest are not read");
                    _cache.Releases = releases;
                    // The first page unchanged would not say that a later one is: several pages are asked for whole.
                    _cache.ETag = page == 1 ? etag : null;
                    _cache.LastChecked = now;
                    break;
                }
                address = next;
            }
        }

        State.LastChecked = _cache.LastChecked;
        Save();
        Recompute(setResult: true);
        _log($"Update check: {State.LastResult}, HTTP {status}, {watch.ElapsedMilliseconds} ms{remaining}");
        State.Raise();
    }

    // GitHub's own, over https: the only addresses a redirect or a next page is followed to.
    private static bool GitHubs(Uri? address) =>
        address is { IsAbsoluteUri: true, IsDefaultPort: true, UserInfo: "" } && address.Scheme == Uri.UriSchemeHttps
        && (address.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase)
            || address.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase));

    // Asks, and follows the address where GitHub has moved a renamed repository to. An answer that is still a
    // redirect was not followed: it led elsewhere, or there was no end to them.
    private async Task<HttpResponseMessage> Get(Uri address, bool first, CancellationToken token)
    {
        for (var moves = 0;; moves++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("GS.Mounts", _running));
            if (first && _cache.ETag is { Length: > 0 } etag && EntityTagHeaderValue.TryParse(etag, out var tag))
                request.Headers.IfNoneMatch.Add(tag);
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                || moves == MostRedirects || response.Headers.Location is not { } to)
                return response;
            if (!to.IsAbsoluteUri) to = new Uri(address, to);
            if (!GitHubs(to)) return response;
            response.Dispose();
            address = to;
        }
    }

    // The next page an answer names, or null for none. False if it names one that is not GitHub's.
    private static bool Next(HttpResponseMessage response, out Uri? next)
    {
        next = null;
        if (!response.Headers.TryGetValues("Link", out var links)) return true;
        if (NextPage.Match(string.Join(", ", links)) is not { Success: true } match) return true;
        return Uri.TryCreate(match.Groups[1].Value.Trim(), UriKind.Absolute, out next) && GitHubs(next);
    }

    private void Failed(string why, Stopwatch watch, HttpResponseMessage? response)
    {
        // An answer, even a refusal, is not asked for again today.
        if (response is not null) Save();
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
        var unreadable = 0;
        using var document = JsonDocument.Parse(json);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            // One that cannot be read does not lose the others.
            try
            {
                if (Release(item) is { } release) releases.Add(release);
            }
            catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException)
            {
                unreadable++;
                _log("Update check: a release in the answer cannot be read and is ignored");
            }
        }
        // Nothing at all to read says nothing about being up to date.
        if (releases.Count == 0 && unreadable > 0) throw new JsonException("No release can be read");
        return releases;
    }

    private UpdateRelease? Release(JsonElement item)
    {
        if (item.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return null;
        var tag = item.GetProperty("tag_name").GetString() ?? "";
        if (Read(tag) is not { } version)
        {
            _log($"Update check: the release tag '{Cut(tag, MostName)}' is not a version and is ignored");
            return null;
        }
        string Word(string name) =>
            item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? ""
                : "";
        DateTimeOffset? published = item.TryGetProperty("published_at", out var at)
                                    && at.ValueKind == JsonValueKind.String && at.TryGetDateTimeOffset(out var when)
            ? when
            : null;
        string? installer = null;
        if (item.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            installer = assets.EnumerateArray()
                .Select(a => a.TryGetProperty("name", out var n) ? n.GetString() : null)
                .FirstOrDefault(n => n is not null && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        var name = Word("name");
        return new UpdateRelease(
            tag, version.ToNormalizedString(),
            (item.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) || version.IsPrerelease,
            published, Word("html_url"), Cut(name.Length == 0 ? tag : name, MostName), Cut(Word("body"), MostNotes),
            installer);
    }

    // The version a tag gives, or null when the tag is not a version.
    private static NuGetVersion? Read(string? tag) =>
        tag is not null && VersionTag.IsMatch(tag) && NuGetVersion.TryParse(tag.TrimStart('v', 'V'), out var version)
            ? version
            : null;

    private string? SkippedText() => _cache.SkippedVersions is { Count: > 0 } all ? string.Join(", ", all) : null;

    private static string Cut(string text, int most) => text.Length <= most ? text : text[..most];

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
            // Every release that is newer than this one and counts, the newest first.
            var newer = _cache.Releases
                .Where(r => include || !r.IsPreRelease)
                .Select(r => (Release: r, Version: NuGetVersion.Parse(r.Version)))
                .Where(r => VersionComparer.VersionRelease.Compare(r.Version, _runningVersion) > 0)
                .OrderByDescending(r => r.Version, VersionComparer.VersionRelease)
                .ToList();
            var skipped = (_cache.SkippedVersions ?? [])
                .Select(s => NuGetVersion.TryParse(s, out var version) ? version : null)
                .Where(v => v is not null)
                .ToList();
            // A skipped version hides itself only: the newest that was not skipped is offered, older or not.
            var offered = newer.FirstOrDefault(r => !skipped.Any(s => VersionComparer.VersionRelease.Equals(s, r.Version)));
            if (offered.Release is not null)
            {
                available = offered.Release;
                (result, outcome, detail) = ($"{available.Version} available", UpdateOutcome.Available, available.Version);
            }
            else if (newer.Count > 0)
                (result, outcome, detail) = ($"{newer[0].Release.Version} skipped", UpdateOutcome.Skipped, newer[0].Release.Version);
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
            if (!File.Exists(path)) return;
            _cache = JsonSerializer.Deserialize<Cache>(File.ReadAllText(path)) ?? new Cache();
            // Whatever is in it that could not have been written by this is left out. A label in the version makes a
            // pre-release, whatever the file says.
            var kept = (_cache.Releases ?? [])
                .Where(r => r is not null && Read(r.Tag) is not null && NuGetVersion.TryParse(r.Version, out _))
                .Select(r => NuGetVersion.Parse(r.Version).IsPrerelease && !r.IsPreRelease ? r with { IsPreRelease = true } : r)
                .ToList();
            // A list that lost anything is not the list the ETag names: it is asked for afresh, and at once.
            if (_cache.Releases is null || kept.Count != _cache.Releases.Count)
                (_cache.ETag, _cache.LastAsked, _cache.LastChecked) = (null, null, null);
            _cache.Releases = kept;
            // A file of an earlier version has only the one skipped version.
            _cache.SkippedVersions = [.. (_cache.SkippedVersions ?? []).Where(s => s is not null)];
            if (_cache.Skipped is { } last && !_cache.SkippedVersions.Contains(last)) _cache.SkippedVersions.Add(last);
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
