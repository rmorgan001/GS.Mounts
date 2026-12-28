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
using System.Text.RegularExpressions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Every notification can be closed with its X.</summary>
public sealed class NoticeTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void It_shows_until_closed()
    {
        var notice = new NoticeViewModel();
        notice.Show("Saved");
        notice.Showing.ShouldBeTrue();

        notice.Close();
        notice.Show("Saved"); // the page drawn again with the same thing to say

        notice.Showing.ShouldBeFalse();
    }

    [Fact]
    public void Something_new_to_say_shows_again()
    {
        var notice = new NoticeViewModel();
        notice.Show("Serial fault");
        notice.Close();

        notice.Show("Position stale");

        notice.Showing.ShouldBeTrue();
    }

    // Asked for by the owner, 2026-12-25: a notification closed on a mount's page was back each time he came back to
    // the page. Only the page that drew it knew it had been closed, and a page left is a page forgotten.
    [Fact]
    public void One_closed_stays_closed_when_its_page_is_left_and_come_back_to()
    {
        var read = new ClosedNotices();
        var notice = new NoticeViewModel(read);
        notice.Show("ConformU", "mount1.site", "mount/1");
        notice.Close();
        notice.Gone("notices"); // the page left for another

        var again = new NoticeViewModel(read);
        again.Show("ConformU", "mount1.site", "mount/1");

        again.Showing.ShouldBeFalse();
    }

    [Fact]
    public void One_closed_shows_again_with_something_new_to_say_and_then_with_the_old()
    {
        var read = new ClosedNotices();
        var notice = new NoticeViewModel(read);
        notice.Show("Serial fault", "mount1.fault", "mount/1");
        notice.Close();
        notice.Gone("notices");

        var again = new NoticeViewModel(read);
        again.Show("Position stale", "mount1.fault", "mount/1");
        again.Showing.ShouldBeTrue();

        again.Show("Serial fault", "mount1.fault", "mount/1");
        again.Showing.ShouldBeTrue();
    }

    // The trouble over and come again is news, though it says the same.
    [Fact]
    public void One_closed_shows_again_when_its_reason_has_gone_and_come_back()
    {
        var read = new ClosedNotices();
        var notice = new NoticeViewModel(read);
        notice.Show("No answer", "mount1.failure", "mount/1");
        notice.Close();
        notice.Gone("mount/1"); // taken off a page that stayed

        var again = new NoticeViewModel(read);
        again.Show("No answer", "mount1.failure", "mount/1");

        again.Showing.ShouldBeTrue();
    }

    [Fact]
    public void One_closed_for_a_mount_is_not_closed_for_another()
    {
        var read = new ClosedNotices();
        var notice = new NoticeViewModel(read);
        notice.Show("ConformU", "mount1.site", "mount/1");
        notice.Close();

        // The same page, turned to another mount, and back.
        notice.Show("ConformU", "mount2.site", "mount/2");
        notice.Showing.ShouldBeTrue();
        notice.Show("ConformU", "mount1.site", "mount/1");
        notice.Showing.ShouldBeFalse();
    }

    [Fact]
    public void One_with_no_name_is_remembered_only_by_its_page()
    {
        var read = new ClosedNotices();
        var notice = new NoticeViewModel(read);
        notice.Show("Saved", null, "settings");
        notice.Close();
        notice.Gone("notices");

        var again = new NoticeViewModel(read);
        again.Show("Saved", null, "settings");

        again.Showing.ShouldBeTrue();
    }

    // One that only closes itself, with nothing for its page to forget, is one that would come back.
    [Fact]
    public void Every_notification_that_only_closes_itself_has_a_name_to_be_remembered_by()
    {
        var nameless = Directory.EnumerateFiles(WebUi(), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "<Notice(\\s[^>]*)?>").Select(m => (f, m.Value)))
            .Where(n => !n.Value.Contains(" Dismissed=") && !n.Value.Contains(" Here=\"true\"")
                        && !n.Value.Contains(" Of=\""))
            .Select(n => $"{Path.GetFileName(n.f)}: {n.Value}")
            .ToArray();

        nameless.ShouldBeEmpty();
        File.ReadAllText(Path.Combine(WebUi(), "WebUiExtensions.cs")).ShouldContain("AddScoped<ViewModels.ClosedNotices>()");
    }

    // So that the same refusal, given again, is seen again.
    [Fact]
    public void A_closed_error_is_forgotten_by_its_page()
    {
        var view = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1));
        view.SyncCommand.Execute(null); // no target typed
        view.ErrorMessage.ShouldNotBeNull();

        view.ClearError();
        view.ErrorMessage.ShouldBeNull();
        view.SyncCommand.Execute(null);

        view.ErrorMessage.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_notification_on_a_page_has_its_X()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var notice = Regex.Match(page,
            "<div class=\"message notice\"[^>]*>.*?Disconnect GS Mount 1.*?<button[^>]*class=\"notice-close\"[^>]*>",
            RegexOptions.Singleline);
        notice.Success.ShouldBeTrue();
        notice.Value.ShouldContain("title=\"Close\"");
    }

    [Fact]
    public async Task A_notification_on_a_page_shows_at_the_foot_of_the_window()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var said = page.IndexOf("Disconnect GS Mount 1", StringComparison.Ordinal);
        var content = page.IndexOf("</main>", StringComparison.Ordinal);
        content.ShouldBeGreaterThan(0);
        said.ShouldBeGreaterThan(content);
        Regex.IsMatch(page[content..said], "class=\"page-notices\"").ShouldBeTrue();
        Regex.Matches(page, "Disconnect GS Mount 1").Count.ShouldBe(1);
    }

    // Seen by the owner, 2026-12-27: with many messages at the foot of a page, the page behind showed through the
    // gaps between them. The strip that holds them has the page's colour for its own, scrolls, and ends beside the
    // messages in the corner, where before it ran on beneath them with the bar that scrolls it.
    [Fact]
    public void The_strip_of_messages_at_the_foot_is_solid_and_ends_beside_the_messages_in_the_corner()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var css = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "wwwroot", "app.css"));

        var strip = Regex.Match(css, @"^\.page-notices \{([^}]*)\}", RegexOptions.Multiline);
        strip.Success.ShouldBeTrue();
        strip.Groups[1].Value.ShouldContain("background: var(--sky)");
        strip.Groups[1].Value.ShouldContain("overflow-y: auto");
        var beside = Regex.Match(css, @"^body:has\(\.toasts\) \.page-notices \{([^}]*)\}", RegexOptions.Multiline);
        beside.Success.ShouldBeTrue();
        beside.Groups[1].Value.ShouldContain("margin-right:");
        beside.Groups[1].Value.ShouldNotContain("padding");
    }

    // At the foot of the page it would lie behind the dialog that it is about.
    [Theory]
    [InlineData("ActionDialogs", "refused")]
    [InlineData("AutoHomeDialog", "refused")]
    [InlineData("GpsDialog", "refused")]
    [InlineData("SpiralDialog", "refused")]
    [InlineData("SetupPartDialog", "refused")]
    [InlineData("ParkCard", "refused")]
    public void A_dialog_keeps_its_own_notification(string page, string about)
    {
        var text = File.ReadAllText(Path.Combine(WebUi(), "Pages", page + ".razor"));

        var notice = text.Split('\n').Single(line => line.Contains("<Notice ") && line.Contains($"About=\"@({about})\""));
        notice.ShouldContain("Here=\"true\"");
    }

    private static string WebUi()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "src", "GS.Mounts.WebUI")))
            folder = folder.Parent;
        return Path.Combine(folder.ShouldNotBeNull().FullName, "src", "GS.Mounts.WebUI");
    }

    // A message written straight into a page would have no X.
    [Fact]
    public void No_page_writes_a_notification_of_its_own()
    {
        var own = Directory.EnumerateFiles(WebUi(), "*.razor", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(File.ReadAllText(f), "<(p|div) class=\"(message|banner)[ \"]"))
            .Select(Path.GetFileName)
            .ToArray();

        own.ShouldBeEmpty();
    }
}
