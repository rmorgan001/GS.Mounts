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
using System.Text.Json;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Updates;
using GS.Mounts.Infrastructure.Updates;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The daily check for a newer release (docs/specs/update-check.md).</summary>
public sealed class UpdateCheckTests : IDisposable
{
    private sealed class Github : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Requests = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Answer = _ => throw new HttpRequestException("no network");

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request);
            return Task.FromResult(Answer(request));
        }

        public void Releases(params object[] releases) =>
            Answer = _ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(releases))
                };
                response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"");
                return response;
            };
    }

    private static object Release(string tag, bool pre = false, bool draft = false, string? exe = "GSMounts-Setup.exe",
        string notes = "Notes") =>
        new
        {
            tag_name = tag, name = $"GreenSwamp Mounts {tag}", draft, prerelease = pre,
            published_at = "2026-12-17T19:30:27Z", html_url = $"https://github.com/rmorgan001/GS.Mounts/releases/tag/{tag}",
            body = notes,
            assets = exe is null
                ? Array.Empty<object>()
                : new object[] { new { name = "readme.txt" }, new { name = exe } }
        };

    private readonly Github _github = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly List<string> _log = [];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-update-" + Guid.NewGuid().ToString("N"));
    private UpdateSettings _settings = new();
    private readonly List<UpdateChecker> _made = [];

    public void Dispose()
    {
        foreach (var made in _made) made.Dispose();
        _github.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private UpdateChecker Checker(string running = "1.4.2", bool developer = false)
    {
        var checker = new UpdateChecker(
            new HttpClient(_github, false), () => _settings, running, developer, _folder, _clock, _log.Add);
        _made.Add(checker);
        return checker;
    }

    [Fact]
    public async Task A_newer_release_is_available_and_the_request_is_plain()
    {
        _github.Releases(Release("v1.5.0"), Release("v1.4.0"));
        var checker = Checker();

        await checker.CheckAsync(force: false);

        checker.State.Available!.Version.ShouldBe("1.5.0");
        checker.State.Available.HtmlUrl.ShouldBe("https://github.com/rmorgan001/GS.Mounts/releases/tag/v1.5.0");
        checker.State.Available.InstallerName.ShouldBe("GSMounts-Setup.exe");
        checker.State.LastResult.ShouldBe("1.5.0 available");
        var request = _github.Requests.Single();
        request.RequestUri!.ToString().ShouldBe("https://api.github.com/repos/rmorgan001/GS.Mounts/releases?per_page=100");
        request.Headers.Accept.ToString().ShouldBe("application/vnd.github+json");
        request.Headers.UserAgent.ToString().ShouldBe("GS.Mounts/1.4.2");
        request.Headers.Authorization.ShouldBeNull();
    }

    [Fact]
    public async Task The_same_version_is_up_to_date_and_build_metadata_is_dropped()
    {
        _github.Releases(Release("v1.5.0"));
        var checker = Checker("1.5.0+08c82fc59a9f");

        await checker.CheckAsync(false);

        checker.State.Available.ShouldBeNull();
        checker.State.LastResult.ShouldBe("Up to date");
    }

    [Fact]
    public async Task A_pre_release_counts_only_when_asked_for_and_is_marked()
    {
        _github.Releases(Release("v1.6.0-beta.1", pre: true));
        var checker = Checker();

        await checker.CheckAsync(false);
        checker.State.Available.ShouldBeNull();

        _settings = new UpdateSettings { IncludePreReleases = true };
        await checker.CheckAsync(force: true);
        checker.State.Available!.Version.ShouldBe("1.6.0-beta.1");
        checker.State.Available.IsPreRelease.ShouldBeTrue();
    }

    [Fact]
    public async Task A_pre_release_of_the_running_version_is_older_than_it()
    {
        _github.Releases(Release("v1.5.0"));

        var checker = Checker("1.5.0-beta.2");
        await checker.CheckAsync(false);

        checker.State.Available!.Version.ShouldBe("1.5.0");
    }

    [Fact]
    public async Task A_draft_and_a_tag_that_is_not_a_version_are_ignored_and_the_tag_is_logged_once()
    {
        _github.Releases(Release("v1.7.0", draft: true), Release("latest-nightly"), Release("v1.5.0"));
        var checker = Checker();

        await checker.CheckAsync(false);

        checker.State.Available!.Version.ShouldBe("1.5.0");
        _log.Count(l => l.Contains("latest-nightly")).ShouldBe(1);
    }

    [Fact]
    public async Task A_release_without_an_installer_has_no_installer_name()
    {
        _github.Releases(Release("v1.5.0", exe: null));
        var checker = Checker();

        await checker.CheckAsync(false);

        checker.State.Available!.InstallerName.ShouldBeNull();
    }

    [Fact]
    public async Task Skipping_a_version_hides_it_across_restarts_until_a_newer_one_comes()
    {
        _github.Releases(Release("v1.5.0"));
        var checker = Checker();
        await checker.CheckAsync(false);

        checker.Skip();
        checker.State.Available.ShouldBeNull();
        checker.State.Skipped.ShouldBe("1.5.0");

        var restarted = Checker();
        await restarted.CheckAsync(false);
        restarted.State.Available.ShouldBeNull();
        restarted.State.Skipped.ShouldBe("1.5.0");

        _github.Releases(Release("v1.5.1"), Release("v1.5.0"));
        await restarted.CheckAsync(force: true);
        restarted.State.Available!.Version.ShouldBe("1.5.1");

        restarted.ClearSkip();
        restarted.State.Skipped.ShouldBeNull();
    }

    [Fact]
    public async Task No_network_and_a_rate_limit_are_silent_apart_from_one_log_line()
    {
        var checker = Checker();

        await checker.CheckAsync(false);
        checker.State.Available.ShouldBeNull();
        checker.State.LastResult.ShouldStartWith("Failed");
        _log.Count.ShouldBe(1);

        _github.Answer = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);
        await checker.CheckAsync(force: true);
        checker.State.LastResult.ShouldBe("Failed: 403");
        _log.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_failed_check_keeps_the_result_that_was_cached()
    {
        _github.Releases(Release("v1.5.0"));
        var checker = Checker();
        await checker.CheckAsync(false);

        _github.Answer = _ => throw new HttpRequestException("no network");
        await checker.CheckAsync(force: true);

        checker.State.Available!.Version.ShouldBe("1.5.0");
        checker.State.LastResult.ShouldStartWith("Failed");
    }

    [Fact]
    public async Task It_calls_github_once_a_day_and_the_cache_is_used_in_between()
    {
        _github.Releases(Release("v1.5.0"));
        var first = Checker();
        await first.CheckAsync(false);

        // Three restarts in one day: nothing more is asked of GitHub, and the cached result is shown.
        for (var i = 0; i < 3; i++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            var restarted = Checker();
            await restarted.CheckAsync(false);
            restarted.State.Available!.Version.ShouldBe("1.5.0");
        }
        _github.Requests.Count.ShouldBe(1);

        _clock.Advance(TimeSpan.FromHours(22));
        await Checker().CheckAsync(false);
        _github.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Check_now_ignores_the_day_and_asks_with_the_etag_and_a_304_reuses_the_list()
    {
        _github.Releases(Release("v1.5.0"));
        var checker = Checker();
        await checker.CheckAsync(false);

        _github.Answer = _ => new HttpResponseMessage(HttpStatusCode.NotModified);
        await checker.CheckAsync(force: true);

        _github.Requests.Count.ShouldBe(2);
        _github.Requests[1].Headers.IfNoneMatch.ToString().ShouldBe("\"v1\"");
        checker.State.Available!.Version.ShouldBe("1.5.0");
        checker.State.LastResult.ShouldBe("1.5.0 available");
    }

    [Fact]
    public async Task Nothing_leaves_the_computer_when_the_check_is_off_or_the_build_is_a_developer_build()
    {
        _github.Releases(Release("v1.5.0"));
        _settings = new UpdateSettings { CheckDaily = false };
        var off = Checker();
        await off.CheckAsync(false);
        await off.CheckAsync(force: true);

        _settings = new UpdateSettings();
        var developer = Checker(developer: true);
        await developer.CheckAsync(false);
        await developer.CheckAsync(force: true);

        _github.Requests.ShouldBeEmpty();
        off.State.Available.ShouldBeNull();
        developer.State.Available.ShouldBeNull();
    }

    [Fact]
    public async Task It_waits_thirty_seconds_after_it_is_started_then_checks_once_a_day()
    {
        _github.Releases(Release("v1.5.0"));
        var checker = Checker();
        var changed = new SemaphoreSlim(0);
        checker.State.Changed += () => changed.Release();

        checker.Start();
        _clock.Advance(TimeSpan.FromSeconds(29));
        _github.Requests.ShouldBeEmpty();

        _clock.Advance(TimeSpan.FromSeconds(2));
        (await changed.WaitAsync(TimeSpan.FromSeconds(10))).ShouldBeTrue();
        _github.Requests.Count.ShouldBe(1);
        checker.State.Available!.Version.ShouldBe("1.5.0");

        _clock.Advance(TimeSpan.FromHours(25));
        (await changed.WaitAsync(TimeSpan.FromSeconds(10))).ShouldBeTrue();
        _github.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Release_notes_are_kept_as_text_exactly_as_received()
    {
        _github.Releases(Release("v1.5.0", notes: "<script>alert(1)</script>\n- fixed"));
        var checker = Checker();

        await checker.CheckAsync(false);

        checker.State.Available!.Notes.ShouldBe("<script>alert(1)</script>\n- fixed");
    }

    [Fact]
    public async Task The_outcome_is_a_kind_and_a_detail_for_the_pages_to_say_in_their_own_words()
    {
        _github.Releases(Release("v1.5.0"));
        var checker = Checker();

        await checker.CheckAsync(false);
        (checker.State.Outcome, checker.State.Detail).ShouldBe((UpdateOutcome.Available, "1.5.0"));

        checker.Skip();
        (checker.State.Outcome, checker.State.Detail).ShouldBe((UpdateOutcome.Skipped, "1.5.0"));

        _github.Answer = _ => new HttpResponseMessage(HttpStatusCode.Forbidden);
        await checker.CheckAsync(force: true);
        (checker.State.Outcome, checker.State.Detail).ShouldBe((UpdateOutcome.Failed, "403"));

        _github.Releases(Release("v1.4.2"));
        await checker.CheckAsync(force: true);
        checker.State.Outcome.ShouldBe(UpdateOutcome.UpToDate);
    }

    [Fact]
    public void A_developer_build_says_so_so_the_page_can_show_it_off_and_a_switched_off_check_does_not()
    {
        Checker(developer: true).State.DeveloperBuild.ShouldBeTrue();
        Checker("1.4.2-dev").State.DeveloperBuild.ShouldBeTrue();

        _settings = new UpdateSettings { CheckDaily = false };
        Checker().State.DeveloperBuild.ShouldBeFalse();
    }
}
