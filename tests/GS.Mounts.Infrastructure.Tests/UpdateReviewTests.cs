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
        while (!done() && watch.Elapsed < TimeSpan.FromSeconds(5)) Thread.Sleep(10);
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
}
