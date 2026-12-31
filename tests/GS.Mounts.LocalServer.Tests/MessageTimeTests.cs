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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Layout;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A message at the foot of a page that says something was done, or why it was not, goes by itself after the time set
/// for that page; asked for by the owner on 2026-12-30.
/// </summary>
public sealed class MessageTimeTests : IDisposable
{
    private const string Words = "The mount would not park.";

    private readonly SessionHarness _h = new();
    private readonly AlertService _alerts;
    private readonly FakeTimeProvider _time = new();

    public MessageTimeTests() => _alerts = new AlertService(_h.Monitor, TimeProvider.System);

    public void Dispose() => _h.Dispose();

    private sealed class FixedPage : NavigationManager
    {
        public FixedPage(string path) => Initialize("http://localhost/", "http://localhost/" + path);
    }

    private sealed record Drawn(
        ServiceProvider Services, TestRenderer Pages, Func<string, Task> Say, Func<bool> Gone) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            ((IDisposable)Pages).Dispose();
            return Services.DisposeAsync();
        }
    }

    // A message at the foot of the page at an address, with the time set for warnings and information, or all the times.
    // Say draws the page again, with these words.
    private async Task<Drawn> Message(
        string path, int seconds, string? of = null, bool here = false,
        ServerSettings? times = null, ClosedNotices? closed = null)
    {
        var services = new ServiceCollection()
            .AddLogging(b => b.ClearProviders())
            .AddLocalization()
            .AddSingleton<IAlertService>(_alerts)
            .AddSingleton(closed ?? new ClosedNotices())
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton(new AlertPreferences(
                () => true, CloseAfterSeconds: (times ?? new ServerSettings { CloseAfterSeconds = seconds }).ClosesAfter))
            .AddSingleton<NavigationManager>(new FixedPage(path))
            .BuildServiceProvider();
        var pages = new TestRenderer(services);
        var board = new NoticeBoard();
        var gone = false;
        Task Say(string words) => pages.Show(page =>
        {
            page.OpenComponent<CascadingValue<NoticeBoard>>(0);
            page.AddComponentParameter(1, nameof(CascadingValue<NoticeBoard>.Value), board);
            page.AddComponentParameter(2, nameof(CascadingValue<NoticeBoard>.ChildContent), (RenderFragment)(builder =>
            {
                builder.OpenComponent<Notice>(0);
                builder.AddComponentParameter(1, nameof(Notice.About), words);
                builder.AddComponentParameter(
                    2, nameof(Notice.ChildContent), (RenderFragment)(content => content.AddContent(0, words)));
                // One with a name closes itself; the page forgets the others.
                if (of is null)
                    builder.AddComponentParameter(
                        3, nameof(Notice.Dismissed), new EventCallback(null, (Action)(() => gone = true)));
                builder.AddComponentParameter(4, nameof(Notice.Of), of);
                builder.AddComponentParameter(6, nameof(Notice.Here), here);
                builder.CloseComponent();
            }));
            page.CloseComponent();
        });
        await Say(Words);
        board.Notices.Count.ShouldBe(here ? 0 : 1);
        return new Drawn(services, pages, Say, () => gone || board.Notices.Any(n => !n.Showing));
    }

    // The clock is moved on, and whatever that set going on the page's thread is let finish.
    private async Task Pass(TestRenderer pages, double seconds)
    {
        _time.Advance(TimeSpan.FromSeconds(seconds));
        await pages.Dispatcher.InvokeAsync(() => { });
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_goes_after_the_time_set_and_its_notice_stays_unread()
    {
        _alerts.Raise("park", AlertSeverity.Warning, 1, "Mount", Words);
        await using var message = await Message("mount/1/pec", 15);

        await Pass(message.Pages, 10);
        await message.Say(Words); // a page that draws itself again does not start the time anew
        await Pass(message.Pages, 4);
        message.Gone().ShouldBeFalse();
        await Pass(message.Pages, 1);
        message.Gone().ShouldBeTrue();

        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue("nobody has said they read it");
    }

    // The level is that of the notice which tells of the message; the owner's choice of 2026-12-31 is that a critical one
    // and an error stay.
    [Theory]
    [InlineData(AlertSeverity.Critical, 0)]
    [InlineData(AlertSeverity.Error, 0)]
    [InlineData(AlertSeverity.Warning, 15)]
    [InlineData(AlertSeverity.Info, 15)]
    [InlineData(AlertSeverity.Critical, 40, 10)]
    [InlineData(AlertSeverity.Error, 30, 10)]
    [InlineData(AlertSeverity.Warning, 20, 10)]
    [InlineData(AlertSeverity.Info, 10, 10)]
    [InlineData(AlertSeverity.Warning, 20, 10, "settings")] // the same on every page
    public async Task Each_level_has_its_own_time_at_the_foot_and_in_the_corner(
        AlertSeverity level, int seconds, int? set = null, string page = "mount/1")
    {
        var times = set is null ? new ServerSettings() : new ServerSettings
        {
            CloseCriticalAfterSeconds = 40, CloseErrorAfterSeconds = 30, CloseWarningAfterSeconds = 20,
            CloseAfterSeconds = 10
        };
        var corner = new ToastsViewModel(_alerts, _time) { Warnings = true, ClosesAfter = times.ClosesAfter };
        _alerts.Raise("told", level, PageFailures.MountOf(page), "Mount", Words);
        corner.Refresh();
        await using var message = await Message(page, 0, times: times);

        await Pass(message.Pages, seconds > 0 ? seconds - 1 : 3600);
        corner.Refresh();
        message.Gone().ShouldBeFalse();
        // Information makes no message in the corner.
        corner.Shown.Count.ShouldBe(level == AlertSeverity.Info ? 0 : 1);
        if (seconds == 0) return;
        await Pass(message.Pages, 1);
        corner.Refresh();
        message.Gone().ShouldBeTrue();
        corner.Shown.ShouldBeEmpty();
    }

    // Settings saved while there was one time for all: a user's own goes on for warnings, as for information.
    [Fact]
    public void The_one_time_of_before_is_kept_for_warnings()
    {
        var saved = System.Text.Json.JsonSerializer.Deserialize<ServerSettings>("""{"CloseAfterSeconds":40}""")!;

        Enum.GetValues<AlertSeverity>().ToDictionary(level => level, saved.ClosesAfter).ShouldBe(
            new Dictionary<AlertSeverity, int>
            {
                [AlertSeverity.Info] = 40, [AlertSeverity.Warning] = 40, [AlertSeverity.Error] = 0,
                [AlertSeverity.Critical] = 0
            }, ignoreOrder: true);
    }

    [Fact]
    public async Task Other_words_in_the_same_place_get_their_whole_time()
    {
        await using var message = await Message("mount/1", 15);

        await Pass(message.Pages, 10);
        await message.Say("The mount would not stop.");
        await Pass(message.Pages, 14);
        message.Gone().ShouldBeFalse();
        await Pass(message.Pages, 1);
        message.Gone().ShouldBeTrue();
    }

    [Fact]
    public void The_settings_page_keeps_the_times_typed()
    {
        var server = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, slots: _h.Slots));
        (server.CloseCriticalAfterSeconds, server.CloseErrorAfterSeconds, server.CloseWarningAfterSeconds,
            server.CloseAfterSeconds).ShouldBe(("0", "0", "15", "15"));
        (server.CloseCriticalAfterSeconds, server.CloseErrorAfterSeconds, server.CloseWarningAfterSeconds,
            server.CloseAfterSeconds) = ("60", "50", "40", "30");
        server.Save().ShouldBeTrue(server.ErrorMessage);
        var on = _h.Settings.Server;
        (on.CloseCriticalAfterSeconds, on.CloseErrorAfterSeconds, on.CloseWarningAfterSeconds, on.CloseAfterSeconds)
            .ShouldBe((60, 50, 40, 30));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    public void The_time_is_none_or_up_to_ten_minutes(int seconds, bool allowed)
    {
        SettingsValidator.Check(new ServerSettings { CloseErrorAfterSeconds = seconds })
            .Any(p => p.Path == "closeErrorAfterSeconds").ShouldBe(!allowed);
    }

    [Fact]
    public async Task One_of_something_still_true_goes_too_and_is_said_again_when_the_page_is_come_back_to()
    {
        var closed = new ClosedNotices();
        await using (var message = await Message("mount/1", 15, "mount1.stale", closed: closed))
        {
            await Pass(message.Pages, 14);
            message.Gone().ShouldBeFalse();
            await Pass(message.Pages, 1);
            message.Gone().ShouldBeTrue();
        }

        closed.Has("mount1.stale", Words).ShouldBeFalse();
    }

    [Theory]
    [InlineData(15, null, true)] // in a dialog, not at the foot
    [InlineData(0, null, false)] // no time set
    [InlineData(0, "mount1.stale", false)]
    public async Task These_stay_until_closed(int seconds, string? of, bool here)
    {
        await using var message = await Message("mount/1", seconds, of, here);

        await Pass(message.Pages, 3600);
        message.Gone().ShouldBeFalse();
    }
}
