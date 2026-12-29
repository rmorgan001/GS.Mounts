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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Layout;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The left menu leaves out what is hidden, and nothing else changes: hiding is for room only (asked for by the owner,
/// 2026-12-29).
/// </summary>
public sealed class HiddenMenuTests : IDisposable
{
    private static readonly string[] Thirteen =
    [
        "overview", "mount1", "mount2", "mount3", "mount4", "mount5", "mount6", "sites", "settings", "notices", "logs",
        "support", "donation"
    ];

    private sealed class At : NavigationManager
    {
        public At() => Initialize("http://localhost:5050/", "http://localhost:5050/");
        protected override void NavigateToCore(string uri, NavigationOptions options) { }
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    // The settings, counting who listens for a save.
    private sealed class Counted(ISettingsService inner) : ISettingsService
    {
        private int _listeners;

        public int Listeners => Volatile.Read(ref _listeners);

        public ServerSettings Server => inner.Server;
        public string? Warning => inner.Warning;
        public bool IsReadOnly => inner.IsReadOnly;

        public event EventHandler<int>? SlotChanged
        {
            add => inner.SlotChanged += value;
            remove => inner.SlotChanged -= value;
        }

        public event EventHandler? ServerChanged
        {
            add
            {
                inner.ServerChanged += value;
                Interlocked.Increment(ref _listeners);
            }
            remove
            {
                inner.ServerChanged -= value;
                Interlocked.Decrement(ref _listeners);
            }
        }

        public SlotSettings GetSlot(int slot) => inner.GetSlot(slot);
        public void UpdateSlot(int slot, SlotSettings settings) => inner.UpdateSlot(slot, settings);

        public SlotSettings UpdateSlot(int slot, Func<SlotSettings, SlotSettings> change) =>
            inner.UpdateSlot(slot, change);

        public void UpdateServer(ServerSettings settings) => inner.UpdateServer(settings);
        public void WatchSessions(Func<int, bool> isRunning) => inner.WatchSessions(isRunning);
    }

    private readonly SessionHarness _h = new();

    public static TheoryData<string> Items => [.. MenuItems.All];

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private void Hide(params string[] names) =>
        _h.Settings.UpdateServer(_h.Settings.Server with { HiddenMenuItems = names });

    private Task<WebUiHost> Host(IAlertService? alerts = null)
    {
        var port = TestPort.Next();
        return WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock),
            server: new ServerSetup(_h.Settings, _h.Clock, port), alerts: alerts, settings: _h.Settings);
    }

    // A page that is refused or missing fails here, by its status.
    private static async Task<string> Page(WebUiHost host, string address = "/")
    {
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(address));
    }

    private static string Menu(string page)
    {
        var menu = Regex.Match(page, "<nav.*?</nav>", RegexOptions.Singleline).Value;
        menu.ShouldNotBeEmpty();
        return menu;
    }

    private static List<string> Links(string menu) => [.. Regex.Matches(menu, "<a [^>]*>").Select(m => m.Value)];

    // The name of each link, in order; a link with none is an empty name.
    private static List<string> Names(string menu) =>
        [.. Links(menu).Select(link => Regex.Match(link, "data-menu=\"([^\"]*)\"").Groups[1].Value)];

    // The names of the links that have the gap above them.
    private static List<string> Gaps(string menu) =>
        Names(string.Concat(Links(menu).Where(link => Regex.IsMatch(link, "class=\"([^\"]* )?more[ \"]"))));

    // ---- What the menu shows ------------------------------------------------------------------------------------

    [Fact]
    public async Task Nothing_hidden_the_menu_is_as_it_was()
    {
        await using var host = await Host();

        Names(Menu(await Page(host))).ShouldBe(Thirteen);
    }

    [Theory]
    [MemberData(nameof(Items))]
    public async Task Each_item_hidden_is_left_out_and_shown_again(string name)
    {
        await using var host = await Host();

        Hide(name);
        Names(Menu(await Page(host))).ShouldBe(Thirteen.Where(item => item != name));

        Hide();
        Names(Menu(await Page(host))).ShouldBe(Thirteen);
    }

    [Fact]
    public async Task Settings_in_the_file_does_not_hide_Settings()
    {
        await using var host = await Host();

        Hide("settings", "logs");

        Names(Menu(await Page(host))).ShouldBe(Thirteen.Where(item => item != "logs"));
    }

    [Fact]
    public async Task With_everything_hidden_Settings_is_left_and_opens()
    {
        await using var host = await Host();

        Hide([.. MenuItems.All]);

        Links(Menu(await Page(host))).ShouldHaveSingleItem().ShouldContain("href=\"settings\"");
        (await Page(host, "/settings")).ShouldContain("<h2 class=\"full-page\">Settings");
    }

    [Fact]
    public async Task With_Sites_hidden_the_gap_is_above_Settings()
    {
        await using var host = await Host();

        Gaps(Menu(await Page(host))).ShouldBe(["sites"]);

        Hide("sites");
        Gaps(Menu(await Page(host))).ShouldBe(["settings"]);
    }

    [Fact]
    public async Task A_hidden_mount_is_in_the_menu_while_connected()
    {
        _h.Configure(2);
        Hide("mount2");
        await using var host = await Host();
        Names(Menu(await Page(host))).ShouldBe(Thirteen.Where(item => item != "mount2"));

        _h.Slots[2].Connect(1);
        var menu = Menu(await Page(host));
        Names(menu).ShouldBe(Thirteen);
        menu.ShouldContain("<b class=\"number connected\">2</b>");

        _h.Slots[2].Disconnect(1);
        Names(Menu(await Page(host))).ShouldBe(Thirteen.Where(item => item != "mount2"));
    }

    // ---- What hiding does not change ----------------------------------------------------------------------------

    [Fact]
    public async Task Hiding_a_mount_changes_nothing_else()
    {
        _h.Configure(2);
        _h.Slots[2].Connect(1);
        await using var host = await Host();
        // The mounts the phones are listed, by address: the words beside them follow the link, which may falter.
        static List<string> Listed(string page) =>
            [.. Regex.Matches(page, "href=\"(hc/\\d+)\"").Select(link => link.Groups[1].Value)];
        var before = Listed(await Page(host, "/hc"));
        before.ShouldContain("hc/2");
        var mount = _h.Slots[2].ActiveOrNull.ShouldNotBeNull();

        Hide("mount2");

        var table = Regex.Match(await Page(host), "<table class=\"overview.*?</table>", RegexOptions.Singleline).Value;
        table.ShouldContain("href=\"mount/2\"");
        Listed(await Page(host, "/hc")).ShouldBe(before);
        // The very mount that was connected, not one connected again: neither the save nor a page let it go.
        _h.Slots[2].ActiveOrNull.ShouldBeSameAs(mount);
    }

    [Fact]
    public void Stop_all_stops_a_hidden_mount_that_is_moving()
    {
        _h.Configure(2);
        Hide("mount2");
        _h.Slots[2].Connect(1);
        _h.Slots[2].Command(layer => layer.Tracking = true);
        _h.Slots[2].Command(layer => layer.MoveAxis(Axis.Axis1, 1));
        var layer = _h.Slots[2].Mount.Layer;
        SessionHarness.Until(() => layer.Slewing && layer.Tracking, "the hidden mount to move");

        Directory.StopAll();

        SessionHarness.Until(() => !layer.Slewing && !layer.Tracking, "the hidden mount to stop");
    }

    [Theory]
    [InlineData("/", "<h2>Overview</h2>")]
    [InlineData("/mount/2", "<span class=\"slot-name\">GS Mount 2</span>")]
    [InlineData("/sites", "<h2 class=\"full-page\">Sites")]
    [InlineData("/notices", "<h2 class=\"full-page\">Notices")]
    [InlineData("/logs", "<h2 class=\"full-page\">Logs")]
    public async Task A_hidden_page_opens_by_its_address(string address, string heading)
    {
        _h.Configure(2);
        Hide([.. MenuItems.All]);
        await using var host = await Host();

        var page = await Page(host, address);

        Names(Menu(page)).ShouldBe(["settings"]);
        // Not in the menu, which is hidden, so it is the page's own.
        page.ShouldContain(heading);
    }

    [Fact]
    public async Task STOP_ALL_and_the_notice_badge_stay()
    {
        using var alerts = new AlertService(_h.Monitor);
        alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Error, null, "Server", "The clock is out");
        Hide([.. MenuItems.All]);
        await using var host = await Host(alerts);

        var page = await Page(host);

        Names(Menu(page)).ShouldBe(["settings"]);
        var header = Regex.Match(page, "<header.*?</header>", RegexOptions.Singleline).Value;
        Regex.IsMatch(header, "<button [^>]*class=\"stop\"").ShouldBeTrue(header);
        Regex.IsMatch(header, "class=\"alert-centre[ \"].*<button [^>]*class=\"alert-badge\"", RegexOptions.Singleline)
            .ShouldBeTrue(header);
    }

    // ---- A window that is open ----------------------------------------------------------------------------------

    private ServiceProvider ForWindow(ISettingsService settings) =>
        new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<ISlotDirectory>(Directory).AddSingleton(settings)
            .AddSingleton<NavigationManager>(new At()).AddSingleton<IJSRuntime>(new NoScript())
            .BuildServiceProvider();

    // This renderer never calls OnAfterRender, so the layout's two-second redraw is not running: only what the settings
    // tell of a save can have drawn it again.
    [Fact]
    public async Task An_open_window_follows_a_save()
    {
        await using var provider = ForWindow(_h.Settings);
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var window = await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<MainLayout>());
        List<string> Drawn() =>
            Names(Menu(renderer.Dispatcher.InvokeAsync(window.ToHtmlString).GetAwaiter().GetResult()));
        Drawn().ShouldBe(Thirteen);

        Hide("logs");
        SessionHarness.Until(() => !Drawn().Contains("logs"), "the open window to leave out Logs");
        Drawn().ShouldBe(Thirteen.Where(item => item != "logs"));

        Hide();
        SessionHarness.Until(() => Drawn().Contains("logs"), "the open window to show Logs again");
        Drawn().ShouldBe(Thirteen);
    }

    // A window still listening would be kept, with all it holds, for as long as the server runs.
    [Fact]
    public async Task A_closed_window_no_longer_listens_for_saves()
    {
        var settings = new Counted(_h.Settings);
        await using var provider = ForWindow(settings);
        var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        await using (renderer)
        {
            await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<MainLayout>());
            settings.Listeners.ShouldBeGreaterThan(0);
        }

        settings.Listeners.ShouldBe(0);
    }
}
