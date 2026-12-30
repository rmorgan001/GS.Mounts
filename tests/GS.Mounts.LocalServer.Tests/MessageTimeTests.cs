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

    // A message at the foot of the page at an address, with the times set for the mount's pages and for the others.
    // Say draws the page again, with these words.
    private async Task<Drawn> Message(
        string path, int mountSeconds, int serverSeconds, string? of = null, bool stays = false, bool here = false)
    {
        var services = new ServiceCollection()
            .AddLogging(b => b.ClearProviders())
            .AddLocalization()
            .AddSingleton<IAlertService>(_alerts)
            .AddSingleton(new ClosedNotices())
            .AddSingleton<TimeProvider>(_time)
            .AddSingleton(new AlertPreferences(
                () => true, _ => new PageNoticeSettings { CloseAfterSeconds = mountSeconds },
                CloseAfterSeconds: () => serverSeconds))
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
                builder.AddComponentParameter(3, nameof(Notice.Dismissed), new EventCallback(null, (Action)(() => gone = true)));
                builder.AddComponentParameter(4, nameof(Notice.Of), of);
                builder.AddComponentParameter(5, nameof(Notice.Stays), stays);
                builder.AddComponentParameter(6, nameof(Notice.Here), here);
                builder.CloseComponent();
            }));
            page.CloseComponent();
        });
        await Say(Words);
        board.Notices.Count.ShouldBe(here ? 0 : 1);
        return new Drawn(services, pages, Say, () => gone);
    }

    // The clock is moved on, and whatever that set going on the page's thread is let finish.
    private async Task Pass(TestRenderer pages, double seconds)
    {
        _time.Advance(TimeSpan.FromSeconds(seconds));
        await pages.Dispatcher.InvokeAsync(() => { });
        pages.Failures.ShouldBeEmpty();
    }

    [Fact]
    public async Task It_goes_after_the_mounts_time_and_its_notice_stays_unread()
    {
        _alerts.Raise("park", AlertSeverity.Error, 1, "Mount", Words);
        await using var message = await Message("mount/1/pec", mountSeconds: 15, serverSeconds: 5);

        await Pass(message.Pages, 10);
        await message.Say(Words); // a page that draws itself again does not start the time anew
        await Pass(message.Pages, 4);
        message.Gone().ShouldBeFalse();
        await Pass(message.Pages, 1);
        message.Gone().ShouldBeTrue();

        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue("nobody has said they read it");
    }

    [Fact]
    public async Task Other_words_in_the_same_place_get_their_whole_time()
    {
        await using var message = await Message("mount/1", mountSeconds: 15, serverSeconds: 15);

        await Pass(message.Pages, 10);
        await message.Say("The mount would not stop.");
        await Pass(message.Pages, 14);
        message.Gone().ShouldBeFalse();
        await Pass(message.Pages, 1);
        message.Gone().ShouldBeTrue();
    }

    [Fact]
    public async Task A_page_of_no_mount_goes_by_the_servers_time()
    {
        await using var message = await Message("settings", mountSeconds: 0, serverSeconds: 5);

        await Pass(message.Pages, 5);
        message.Gone().ShouldBeTrue();
    }

    [Fact]
    public void Both_setup_pages_keep_the_time_typed()
    {
        var server = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, slots: _h.Slots));
        server.CloseAfterSeconds.ShouldBe("15");
        server.CloseAfterSeconds = "30";
        server.Save().ShouldBeTrue(server.ErrorMessage);
        _h.Settings.Server.CloseAfterSeconds.ShouldBe(30);

        var mount = new SlotSetupViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);
        mount.Load();
        mount.NoticeCloseAfterSeconds.ShouldBe("15");
        mount.NoticeCloseAfterSeconds = "0";
        mount.Save().ShouldBeTrue(mount.ErrorMessage);
        _h.Settings.GetSlot(1).PageNotices.CloseAfterSeconds.ShouldBe(0);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(600, true)]
    [InlineData(601, false)]
    public void The_time_is_none_or_up_to_ten_minutes(int seconds, bool allowed)
    {
        SettingsValidator.Check(new ServerSettings { CloseAfterSeconds = seconds })
            .Any(p => p.Path == "closeAfterSeconds").ShouldBe(!allowed);

        var notices = new PageNoticeSettings { CloseAfterSeconds = seconds };
        SettingsValidator.Check(_h.Settings.GetSlot(1) with { PageNotices = notices })
            .Any(p => p.Path == "pageNotices.closeAfterSeconds").ShouldBe(!allowed);
    }

    [Theory]
    [InlineData(15, "mount1.fault", false, false)] // of something still true
    [InlineData(15, null, true, false)] // a question, or words that are needed
    [InlineData(15, null, false, true)] // in a dialog, not at the foot
    [InlineData(0, null, false, false)] // no time set
    public async Task These_stay_until_closed(int seconds, string? of, bool stays, bool here)
    {
        await using var message = await Message("mount/1", seconds, seconds, of, stays, here);

        await Pass(message.Pages, 3600);
        message.Gone().ShouldBeFalse();
    }
}
