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
