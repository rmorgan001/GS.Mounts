// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Text.Json;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Updates;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Updates;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>What the review of the update check found (docs/reviews/spec-review-priority.md).</summary>
public sealed class UpdateReviewTests : IDisposable
{
    private sealed class Github : HttpMessageHandler
    {
        private int _count;
        public Func<HttpRequestMessage, HttpResponseMessage> Answer = _ => throw new HttpRequestException("no network");
        public Uri? Asked;

        public int Requests => Volatile.Read(ref _count);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Asked = request.RequestUri;
            Interlocked.Increment(ref _count);
            return Task.FromResult(Answer(request));
        }

        public void Releases(params object[] releases) => Body(JsonSerializer.Serialize(releases));

        public void Body(string json) =>
            Answer = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
    }

    private static object Release(string tag, bool pre = false, string notes = "Notes", string? name = null) => new
    {
        tag_name = tag, name = name ?? $"GreenSwamp Mounts {tag}", draft = false, prerelease = pre,
        published_at = "2026-12-17T19:30:27Z",
        html_url = $"https://github.com/rmorgan001/GS.Mounts/releases/tag/{tag}", body = notes,
        assets = Array.Empty<object>()
    };

    private static readonly DateTimeOffset Noon = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly Github _github = new();
    private readonly FakeTimeProvider _clock = new(Noon);
    private readonly List<string> _log = [];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-update-" + Guid.NewGuid().ToString("N"));
    private Func<UpdateSettings> _settings;
    private UpdateSettings _saved = new();
    private readonly List<UpdateChecker> _made = [];

    public UpdateReviewTests() => _settings = () => _saved;

    public void Dispose()
    {
        foreach (var made in _made) made.Dispose();
        _github.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private UpdateChecker Checker(string running = "0.1.3", TimeProvider? clock = null)
    {
        var checker = new UpdateChecker(
            new HttpClient(_github, false), () => _settings(), running, false, _folder, clock ?? _clock, line =>
            {
                lock (_log) _log.Add(line);
            });
        _made.Add(checker);
        return checker;
    }

    private static void Until(Func<bool> done)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // The limit is for a test that has failed: long, so that a busy computer is not taken for one.
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(30)) Thread.Sleep(10);
        done().ShouldBeTrue();
    }

    [Theory]
    [InlineData("0.1.3", "v0.1.04", "0.1.4")]
    [InlineData("0.1.04+08c82fc59a9f", "v0.1.05", "0.1.5")]
    [InlineData("0.1.04", "v0.1.10", "0.1.10")]
    [InlineData("1.2.3", "v1.2.3.4", "1.2.3.4")]
    public async Task A_version_with_a_leading_zero_or_four_parts_is_read(string running, string tag, string found)
    {
        _github.Releases(Release(tag));
        var checker = Checker(running);

        await checker.CheckAsync(false);

        checker.State.DeveloperBuild.ShouldBeFalse();
        checker.State.Available!.Version.ShouldBe(found);
    }

    [Fact]
    public async Task A_running_version_that_cannot_be_read_is_not_called_a_developer_build()
    {
        var checker = Checker("unknown");

        await checker.CheckAsync(true);

        checker.State.DeveloperBuild.ShouldBeFalse();
        checker.State.Enabled.ShouldBeFalse();
        _github.Requests.ShouldBe(0);
        _log.ShouldContain(l => l.Contains("unknown"));
    }

    [Theory]
    [InlineData("""{ "Releases": null }""")]
    [InlineData("""{ "Releases": [ null ] }""")]
    [InlineData("""{ "Releases": [ { "Tag": "v1.0.0" } ] }""")]
    [InlineData("""{ "Releases": [ { "Tag": "v1", "Version": "bad" } ] }""")]
    [InlineData("""[ 1 ]""")]
    public async Task A_cache_file_with_the_wrong_content_is_set_aside(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "update-check.json"), content);
        _github.Releases(Release("v0.2.0"));
        var checker = Checker();

        await checker.CheckAsync(true);

        checker.State.Available!.Version.ShouldBe("0.2.0");
    }

    [Fact]
    public void Null_update_settings_in_the_file_are_the_usual_ones()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "settings.json"),
            $$"""{ "schemaVersion": {{SettingsService.CurrentVersion}}, "server": { "updates": null }, "slots": [] }""");

        var settings = new SettingsService(_folder);

        settings.Server.Updates.ShouldBe(new UpdateSettings());
    }

    [Fact]
    public async Task A_full_release_behind_many_pre_releases_is_still_read()
    {
        _github.Releases(Release("v0.2.0"));

        await Checker().CheckAsync(false);

        _github.Asked!.Query.ShouldBe("?per_page=100");
    }

    [Fact]
    public async Task A_change_of_the_settings_is_followed_at_once()
    {
        _saved = new UpdateSettings { CheckDaily = false };
        _github.Releases(Release("v0.3.0-beta.1", pre: true), Release("v0.2.0"));
        var checker = Checker();
        await checker.CheckAsync(false);

        _saved = new UpdateSettings { IncludePreReleases = true };
        await checker.SettingsChangedAsync();
        checker.State.Enabled.ShouldBeTrue();
        checker.State.Available!.Version.ShouldBe("0.3.0-beta.1");

        _saved = new UpdateSettings();
        await checker.SettingsChangedAsync();
        checker.State.Available!.Version.ShouldBe("0.2.0");
        _github.Requests.ShouldBe(1);

        _saved = new UpdateSettings { CheckDaily = false };
        await checker.SettingsChangedAsync();
        (checker.State.Enabled, checker.State.Available).ShouldBe((false, (UpdateRelease?)null));
    }

    [Fact]
    public async Task A_change_of_other_settings_asks_nothing()
    {
        var checker = Checker();

        await checker.SettingsChangedAsync();

        _github.Requests.ShouldBe(0);
    }

    [Fact]
    public async Task An_answer_too_large_to_be_a_list_of_releases_is_refused()
    {
        _github.Body("[" + new string(' ', 6_000_000) + "]");
        var checker = Checker();

        await checker.CheckAsync(false);

        checker.State.LastResult.ShouldStartWith("Failed");
    }

    [Fact]
    public async Task A_check_made_with_the_clock_ahead_does_not_stop_the_daily_check()
    {
        _github.Releases(Release("v0.2.0"));
        await Checker(clock: new FakeTimeProvider(Noon.AddDays(365))).CheckAsync(false);

        await Checker().CheckAsync(false);

        _github.Requests.ShouldBe(2);
    }

    [Fact]
    public async Task A_check_that_falls_due_while_running_is_made_within_the_hour()
    {
        _github.Releases(Release("v0.2.0"));
        await Checker().CheckAsync(false);
        _clock.Advance(TimeSpan.FromHours(23));
        var checker = Checker();
        var raised = 0;
        checker.State.Changed += () => Interlocked.Increment(ref raised);
        checker.Start();
        _clock.Advance(TimeSpan.FromSeconds(31));
        Until(() => Volatile.Read(ref raised) == 1);
        _github.Requests.ShouldBe(1);

        _clock.Advance(TimeSpan.FromHours(1));

        Until(() => _github.Requests == 2);
    }

    [Fact]
    public async Task A_refusal_counts_as_the_days_check_and_no_network_does_not()
    {
        for (var i = 0; i < 2; i++) await Checker().CheckAsync(false);
        _github.Requests.ShouldBe(2);

        _github.Answer = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);
        for (var i = 0; i < 3; i++) await Checker().CheckAsync(false);

        _github.Requests.ShouldBe(3);
    }

    [Fact]
    public async Task One_release_that_cannot_be_read_does_not_lose_the_others()
    {
        _github.Body("""
            [ { "name": "no tag" }, 7,
              { "tag_name": "v0.1.9", "published_at": null, "name": 4 },
              { "tag_name": "v0.2.0", "published_at": null, "html_url": "" } ]
            """);
        var checker = Checker();

        await checker.CheckAsync(false);

        checker.State.Available!.Version.ShouldBe("0.2.0");
    }

    [Fact]
    public async Task An_answer_with_nothing_readable_is_a_failure_and_not_up_to_date()
    {
        _github.Body("""[ { "name": "no tag" } ]""");
        var checker = Checker();

        await checker.CheckAsync(false);

        checker.State.Outcome.ShouldBe(UpdateOutcome.Failed);
    }

    [Fact]
    public async Task A_skipped_pre_release_does_not_hide_an_older_full_release()
    {
        _saved = new UpdateSettings { IncludePreReleases = true };
        _github.Releases(Release("v2.0.0-beta.1", pre: true), Release("v1.5.0"));
        var checker = Checker();
        await checker.CheckAsync(false);
        checker.Skip();

        _saved = new UpdateSettings();
        await checker.SettingsChangedAsync();

        checker.State.Available!.Version.ShouldBe("1.5.0");
    }

    [Fact]
    public async Task Long_text_from_a_release_is_cut()
    {
        _github.Releases(Release("v0.2.0", notes: new string('a', 100_000), name: new string('n', 10_000)));
        var checker = Checker();

        await checker.CheckAsync(false);

        checker.State.Available!.Name.Length.ShouldBeLessThanOrEqualTo(200);
        var (text, more) = ReleaseNotes.Plain(checker.State.Available.Notes);
        (text.Length <= 2000, more).ShouldBe((true, true));
    }

    [Fact]
    public void A_fault_in_a_daily_check_is_logged_and_the_next_one_still_runs()
    {
        _github.Releases(Release("v0.2.0"));
        var broken = 1;
        _settings = () => Volatile.Read(ref broken) == 1
            ? throw new InvalidOperationException("the settings are broken")
            : _saved;
        Volatile.Write(ref broken, 0);
        var checker = Checker();
        Volatile.Write(ref broken, 1);
        checker.Start();
        _clock.Advance(TimeSpan.FromSeconds(31));
        Until(() =>
        {
            lock (_log) return _log.Any(l => l.Contains("the settings are broken"));
        });

        Volatile.Write(ref broken, 0);
        _clock.Advance(TimeSpan.FromHours(1));

        Until(() => _github.Requests == 1);
    }

    // The fix reviews of 2026-12-24. Releases here are tagged with a plain number and flagged pre-release by GitHub.

    [Fact]
    public async Task A_skipped_pre_release_with_a_plain_number_does_not_hide_an_older_full_release()
    {
        _saved = new UpdateSettings { IncludePreReleases = true };
        _github.Releases(Release("v0.1.8", pre: true), Release("v0.1.7"));
        var checker = Checker("0.1.6");
        await checker.CheckAsync(false);
        checker.State.Available!.Version.ShouldBe("0.1.8");

        checker.Skip();
        checker.State.Available!.Version.ShouldBe("0.1.7");

        _saved = new UpdateSettings();
        await checker.SettingsChangedAsync();
        checker.State.Available!.Version.ShouldBe("0.1.7");
        checker.State.LastResult.ShouldBe("0.1.7 available");
    }

    [Fact]
    public async Task Skipping_the_newest_pre_release_offers_the_one_before_it()
    {
        _saved = new UpdateSettings { IncludePreReleases = true };
        _github.Releases(Release("v0.1.8", pre: true), Release("v0.1.7", pre: true), Release("v0.1.6", pre: true));
        var checker = Checker("0.1.6");
        await checker.CheckAsync(false);

        checker.Skip();

        checker.State.Available!.Version.ShouldBe("0.1.7");
    }

    [Fact]
    public async Task Each_skipped_version_stays_skipped_across_restarts_until_cleared()
    {
        _saved = new UpdateSettings { IncludePreReleases = true };
        _github.Releases(Release("v0.1.8", pre: true), Release("v0.1.7"));
        var checker = Checker("0.1.6");
        await checker.CheckAsync(false);
        checker.Skip();
        checker.Skip();

        // The second skip does not bring the first one back.
        checker.State.Available.ShouldBeNull();
        (checker.State.Outcome, checker.State.Detail).ShouldBe((UpdateOutcome.Skipped, "0.1.8"));
        checker.State.Skipped.ShouldBe("0.1.8, 0.1.7");

        var restarted = Checker("0.1.6");
        await restarted.CheckAsync(false);
        restarted.State.Available.ShouldBeNull();
        restarted.State.Skipped.ShouldBe("0.1.8, 0.1.7");

        _github.Releases(Release("v0.1.9", pre: true), Release("v0.1.8", pre: true), Release("v0.1.7"));
        await restarted.CheckAsync(true);
        restarted.State.Available!.Version.ShouldBe("0.1.9");

        restarted.ClearSkip();
        restarted.State.Skipped.ShouldBeNull();
        _github.Releases(Release("v0.1.8", pre: true), Release("v0.1.7"));
        await restarted.CheckAsync(true);
        restarted.State.Available!.Version.ShouldBe("0.1.8");
    }

    [Fact]
    public async Task A_cache_file_of_an_earlier_version_is_still_read()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "update-check.json"), $$"""
            { "LastChecked": "{{Noon:O}}", "LastAsked": "{{Noon:O}}", "ETag": "\"abc\"", "Skipped": "0.1.8",
              "Releases": [
                { "Tag": "v0.1.9-beta.1", "Version": "0.1.9-beta.1", "HtmlUrl": "", "Name": "", "Notes": "" },
                { "Tag": "v0.1.8", "Version": "0.1.8", "IsPreRelease": true, "HtmlUrl": "", "Name": "", "Notes": "" },
                { "Tag": "v0.1.7", "Version": "0.1.7", "IsPreRelease": false, "HtmlUrl": "", "Name": "", "Notes": "" } ] }
            """);
        var checker = Checker("0.1.6");

        await checker.CheckAsync(false);

        // The label makes 0.1.9-beta.1 a pre-release though the file does not say so, and 0.1.8 is still skipped.
        _github.Requests.ShouldBe(0);
        checker.State.Skipped.ShouldBe("0.1.8");
        checker.State.Available!.Version.ShouldBe("0.1.7");

        _saved = new UpdateSettings { IncludePreReleases = true };
        await checker.SettingsChangedAsync();
        checker.State.Available!.Version.ShouldBe("0.1.9-beta.1");
        checker.State.Available.IsPreRelease.ShouldBeTrue();
    }

    [Theory]
    [InlineData("v2026")]
    [InlineData("2026.12")]
    [InlineData("v1")]
    [InlineData(" 0.1.9 ")]
    [InlineData("v0.1.9 ")]
    [InlineData("v0.1.9\n")]
    [InlineData("v 0.1.9")]
    [InlineData("latest-nightly")]
    [InlineData("vv0.1.9")]
    [InlineData("v0.1.9-")]
    [InlineData("v0.1.9+")]
    [InlineData("v0.1.9.0.0")]
    [InlineData("v0.1.x")]
    [InlineData("v0.1.٩")]
    [InlineData("")]
    public async Task A_tag_that_is_not_a_version_is_ignored(string tag)
    {
        _github.Releases(Release(tag), Release("v0.1.7"));
        var checker = Checker("0.1.6");

        await checker.CheckAsync(false);

        checker.State.Available!.Version.ShouldBe("0.1.7");
        _log.ShouldContain(l => l.Contains("is not a version"));
    }

    [Theory]
    [InlineData("v0.1.8", "0.1.8", false)]
    [InlineData("V0.1.8", "0.1.8", false)]
    [InlineData("0.1.8", "0.1.8", false)]
    [InlineData("v0.1.08", "0.1.8", false)]
    [InlineData("v0.1.8.1", "0.1.8.1", false)]
    [InlineData("v0.1.8-beta.1", "0.1.8-beta.1", true)]
    [InlineData("v0.1.8-rc-1+08c82fc", "0.1.8-rc-1", true)]
    [InlineData("v0.1.8+08c82fc", "0.1.8", false)]
    public async Task A_tag_of_three_or_four_numbers_is_a_version(string tag, string found, bool pre)
    {
        _saved = new UpdateSettings { IncludePreReleases = true };
        _github.Releases(Release(tag), Release("v0.1.7"));
        var checker = Checker("0.1.6");

        await checker.CheckAsync(false);

        checker.State.Available!.Version.ShouldBe(found);
        checker.State.Available.IsPreRelease.ShouldBe(pre);
    }

    [Theory]
    [InlineData("""{ "Tag": "v0.2.0", "Version": "bad" }""")]
    [InlineData("""{ "Tag": "v2026", "Version": "2026.0.0" }""")]
    [InlineData("""null""")]
    public async Task A_cache_file_that_lost_an_entry_is_not_trusted_to_be_the_whole_list(string entry)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "update-check.json"),
            $$"""{ "LastChecked": "{{Noon:O}}", "LastAsked": "{{Noon:O}}", "ETag": "\"abc\"", "Releases": [ {{entry}} ] }""");
        _github.Answer = request =>
        {
            if (request.Headers.IfNoneMatch.Count > 0) return new HttpResponseMessage(HttpStatusCode.NotModified);
            var answer = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new[] { Release("v0.2.0") }))
            };
            answer.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"abc\"");
            return answer;
        };
        var checker = Checker("0.1.6");

        // Not forced: the list is asked for again though a day has not passed.
        await checker.CheckAsync(false);

        _github.Requests.ShouldBe(1);
        checker.State.Available!.Version.ShouldBe("0.2.0");
    }

    [Fact]
    public async Task A_whole_cache_file_keeps_its_etag_and_is_not_asked_for_again_within_the_day()
    {
        _github.Answer = _ =>
        {
            var answer = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new[] { Release("v0.2.0") }))
            };
            answer.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"abc\"");
            return answer;
        };
        await Checker("0.1.6").CheckAsync(false);
        var sent = "";
        _github.Answer = request =>
        {
            sent = request.Headers.IfNoneMatch.ToString();
            return new HttpResponseMessage(HttpStatusCode.NotModified);
        };

        var restarted = Checker("0.1.6");
        await restarted.CheckAsync(false);
        _github.Requests.ShouldBe(1);
        await restarted.CheckAsync(true);

        sent.ShouldBe("\"abc\"");
        restarted.State.Available!.Version.ShouldBe("0.2.0");
    }

    [Theory]
    [InlineData("https://github.com/rmorgan001/GS.Mounts/releases/tag/v0.1.8", true)]
    [InlineData("https://www.github.com/RMorgan001/gs.mounts/releases/tag/v0.1.8", true)]
    [InlineData("https://github.com/someone-else/GS.Mounts/releases/tag/v0.1.8", false)]
    [InlineData("https://github.com/rmorgan001/GS.Mounts.Evil/releases/tag/v0.1.8", false)]
    [InlineData("https://github.com/rmorgan001/GS.Mounts", false)]
    [InlineData("https://github.com/rmorgan001/GS.Mounts/../../someone-else/x/releases", false)]
    [InlineData("https://github.com/rmorgan001/GS.Mounts/%2e%2e/%2e%2e/someone-else/x", false)]
    [InlineData("https://github.com/login?return_to=/rmorgan001/GS.Mounts/", false)]
    [InlineData("https://github.com.evil.example/rmorgan001/GS.Mounts/releases", false)]
    [InlineData("https://github.com@evil.example/rmorgan001/GS.Mounts/releases", false)]
    [InlineData("http://github.com/rmorgan001/GS.Mounts/releases/tag/v0.1.8", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("", false)]
    public void Only_a_page_of_this_repository_is_made_a_link(string url, bool linked)
    {
        var release = new UpdateRelease("v0.1.8", "0.1.8", true, null, url, "", "", null);

        (release.Page() is not null).ShouldBe(linked);
    }

    // ---- The low findings of the fix review of 24 December ---------------------------------------------------

    [Theory]
    [InlineData(" 0.1.3")]
    [InlineData("0.1.3 ")]
    [InlineData("2026")]
    [InlineData("1.2")]
    [InlineData("v0.1.3")]
    public async Task A_running_version_that_is_not_three_numbers_never_asks_and_does_not_throw(string running)
    {
        _github.Releases(Release("v0.2.0"));
        var checker = Checker(running);

        await checker.CheckNowAsync();

        checker.State.Enabled.ShouldBeFalse();
        checker.State.Available.ShouldBeNull();
        _github.Requests.ShouldBe(0);
        _log.ShouldContain(l => l.Contains("is not a version"));
    }

    private const string Second = "https://api.github.com/repositories/1/releases?per_page=100&page=2";

    // A page of releases, which may say where the next page is.
    private static HttpResponseMessage Page(string? next, params object[] releases)
    {
        var answer = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(releases))
        };
        answer.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"abc\"");
        if (next is not null) answer.Headers.TryAddWithoutValidation("Link", $"<{next}>; rel=\"next\", <{next}>; rel=\"last\"");
        return answer;
    }

    private static object[] Hundred() => [.. Enumerable.Range(1, 100).Select(n => Release($"v0.3.{n}", pre: true))];

    [Fact]
    public async Task A_full_release_behind_more_than_a_hundred_pre_releases_is_found()
    {
        var asked = new List<string>();
        _github.Answer = request =>
        {
            asked.Add(request.RequestUri!.AbsoluteUri);
            request.Headers.UserAgent.ToString().ShouldStartWith("GS.Mounts/");
            return request.RequestUri.AbsoluteUri == Second ? Page(null, Release("v0.2.0")) : Page(Second, Hundred());
        };
        var checker = Checker("0.1.6");

        await checker.CheckAsync(false);

        asked.ShouldBe([UpdateChecker.Endpoint, Second]);
        checker.State.Available!.Version.ShouldBe("0.2.0");
    }

    [Fact]
    public async Task A_list_of_several_pages_is_asked_for_whole_the_next_day()
    {
        var tags = new List<bool>();
        _github.Answer = request =>
        {
            tags.Add(request.Headers.IfNoneMatch.Count > 0);
            return request.RequestUri!.AbsoluteUri == Second ? Page(null, Release("v0.2.0")) : Page(Second, Hundred());
        };
        var checker = Checker("0.1.6");
        await checker.CheckAsync(false);

        await checker.CheckAsync(true);

        // The first page unchanged would not say that the second is.
        tags.ShouldBe([false, false, false, false]);
    }

    [Fact]
    public async Task Pages_without_end_are_not_followed_without_end()
    {
        var page = 1;
        _github.Answer = _ => Page($"https://api.github.com/repositories/1/releases?per_page=100&page={++page}",
            Release($"v0.3.{page}", pre: true));
        var checker = Checker("0.1.6");
        _saved = _saved with { IncludePreReleases = true };

        await checker.CheckAsync(false);

        _github.Requests.ShouldBe(10);
        checker.State.Available.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("https://evil.example/repositories/1/releases?page=2")]
    [InlineData("http://api.github.com/repositories/1/releases?page=2")]
    [InlineData("https://api.github.com.evil.example/releases?page=2")]
    [InlineData("https://api.github.com@evil.example/releases?page=2")]
    [InlineData("https://api.github.com:8443/releases?page=2")]
    public async Task A_next_page_that_is_not_GitHub_s_is_not_asked_for(string next)
    {
        _github.Releases(Release("v0.2.0"));
        var checker = Checker("0.1.6");
        await checker.CheckAsync(false);
        _github.Answer = _ => Page(next, Release("v0.9.0"));

        await checker.CheckAsync(true);

        _github.Requests.ShouldBe(2);
        checker.State.Outcome.ShouldBe(UpdateOutcome.Failed);
        checker.State.Available!.Version.ShouldBe("0.2.0", "what was known is still shown");
    }

    private static HttpResponseMessage Moved(HttpStatusCode status, string to)
    {
        var answer = new HttpResponseMessage(status);
        answer.Headers.TryAddWithoutValidation("Location", to);
        return answer;
    }

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently, "https://api.github.com/repositories/123/releases?per_page=100")]
    [InlineData(HttpStatusCode.TemporaryRedirect, "https://api.github.com/repositories/123/releases?per_page=100")]
    [InlineData(HttpStatusCode.Found, "/repositories/123/releases?per_page=100")]
    [InlineData(HttpStatusCode.PermanentRedirect, "https://github.com/repositories/123/releases?per_page=100")]
    public async Task A_repository_that_GitHub_has_moved_is_followed(HttpStatusCode status, string to)
    {
        var asked = new List<string>();
        _github.Answer = request =>
        {
            asked.Add(request.RequestUri!.AbsoluteUri);
            request.Headers.UserAgent.ToString().ShouldStartWith("GS.Mounts/");
            return asked.Count == 1 ? Moved(status, to) : Page(null, Release("v0.2.0"));
        };
        var checker = Checker("0.1.6");

        await checker.CheckAsync(false);

        asked.Count.ShouldBe(2);
        new Uri(asked[1]).Host.ShouldEndWith("github.com");
        asked[1].ShouldEndWith("/repositories/123/releases?per_page=100");
        checker.State.Available!.Version.ShouldBe("0.2.0");
    }

    [Theory]
    [InlineData("https://evil.example/repos/rmorgan001/GS.Mounts/releases")]
    [InlineData("http://api.github.com/repositories/123/releases")]
    [InlineData("https://api.github.com.evil.example/releases")]
    [InlineData("https://api.github.com@evil.example/releases")]
    [InlineData("https://raw.githubusercontent.com/x/y/z")]
    [InlineData("//evil.example/releases")]
    public async Task A_redirect_to_anywhere_but_GitHub_is_a_failed_check_and_is_not_followed(string to)
    {
        _github.Releases(Release("v0.2.0"));
        var checker = Checker("0.1.6");
        await checker.CheckAsync(false);
        var asked = new List<string>();
        _github.Answer = request =>
        {
            asked.Add(request.RequestUri!.AbsoluteUri);
            return asked.Count == 1 ? Moved(HttpStatusCode.Found, to) : Page(null, Release("v0.9.0"));
        };

        await checker.CheckAsync(true);

        asked.ShouldBe([UpdateChecker.Endpoint]);
        checker.State.Outcome.ShouldBe(UpdateOutcome.Failed);
        checker.State.Available!.Version.ShouldBe("0.2.0", "what was known is still shown");
    }

    [Fact]
    public async Task Redirects_without_end_are_not_followed_without_end()
    {
        _github.Answer = _ => Moved(HttpStatusCode.Found, UpdateChecker.Endpoint);
        var checker = Checker("0.1.6");

        await checker.CheckAsync(false);

        _github.Requests.ShouldBeLessThanOrEqualTo(6);
        checker.State.Outcome.ShouldBe(UpdateOutcome.Failed);
    }

    [Fact]
    public async Task The_client_the_checker_is_given_follows_no_redirect_itself()
    {
        // A listener of this computer only: nothing leaves it.
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var met = 0;
        var serving = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    var first = Interlocked.Increment(ref met) == 1;
                    var stream = client.GetStream();
                    _ = await stream.ReadAsync(new byte[8192]);
                    await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(first
                        ? $"HTTP/1.1 302 Found\r\nLocation: http://127.0.0.1:{port}/b\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                        : "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
                }
            }
            catch (Exception e) when (e is System.Net.Sockets.SocketException or ObjectDisposedException or IOException)
            {
            }
        });
        using var http = UpdateChecker.NewClient();

        using var answer = await http.GetAsync($"http://127.0.0.1:{port}/a");

        answer.StatusCode.ShouldBe(HttpStatusCode.Found);
        Volatile.Read(ref met).ShouldBe(1);
        listener.Stop();
        await serving;
    }

    [Fact]
    public void The_releases_are_asked_of_the_repository_whose_pages_are_linked() =>
        UpdateChecker.Endpoint.ShouldBe($"https://api.github.com/repos/{UpdateRelease.Repository}/releases?per_page=100");
}
