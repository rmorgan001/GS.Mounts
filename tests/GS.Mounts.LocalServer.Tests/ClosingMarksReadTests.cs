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
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Layout;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// Asked for by the owner, 2026-12-27: a notice closed on a page is marked read, and a setting on the Server Settings
/// page, "Mark notices as Read", lets closing only take the message off the page. With it, a developer's button that
/// makes notices to try this with.
/// </summary>
public sealed class ClosingMarksReadTests : IDisposable
{
    private sealed class Time : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // The page a message is on.
    private sealed class At : NavigationManager
    {
        public At(string address) => Initialize("http://localhost:5050/", "http://localhost:5050/" + address);
        protected override void NavigateToCore(string uri, NavigationOptions options) { }
    }

    private readonly SessionHarness _h = new();
    private readonly Time _time = new();
    private readonly AlertService _alerts;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gsm-closing-" + Guid.NewGuid().ToString("N"));

    public ClosingMarksReadTests() => _alerts = new AlertService(_h.Monitor, _time);

    public void Dispose()
    {
        _alerts.Dispose();
        _h.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private const string Said = "Connect to PHD2 first";

    private Alert Of(string message) => _alerts.All().Single(a => a.Message == message);

    private ServiceProvider Services(bool? marks, string where = "mount/1/pec")
    {
        var services = new ServiceCollection().AddLogging().AddLocalization()
            .AddSingleton<NavigationManager>(new At(where)).AddSingleton<IAlertService>(_alerts);
        if (marks is { } chosen) services.AddSingleton(new AlertPreferences(() => false, null, () => chosen));
        return services.BuildServiceProvider();
    }

    // ---- The service: which notice tells of what a page said ----------------------------------------------------

    [Fact]
    public void Closing_a_page_s_message_marks_its_notice_read_and_no_other()
    {
        _alerts.Failed(1, Said);
        _alerts.Failed(1, "The mount is parked");

        _alerts.FailureRead(1, Said);

        Of(Said).Acknowledged.ShouldBeTrue();
        Of("The mount is parked").Unread.ShouldBeTrue();
    }

    [Fact]
    public void It_marks_the_alert_that_had_told_of_the_failure_before_the_page_did()
    {
        _alerts.Raise(AlertCatalog.Slew(1), AlertSeverity.Error, 1, "Mount", "Slew: the mount did not answer");
        _alerts.Failed(1, "the mount did not answer");
        // The page's report was not listed beside the alert.
        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();

        _alerts.FailureRead(1, "the mount did not answer");

        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
    }

    [Fact]
    public void It_marks_the_alert_that_took_the_place_of_the_page_s_report()
    {
        _alerts.Failed(1, "the mount did not answer");
        _alerts.Raise(AlertCatalog.Slew(1), AlertSeverity.Error, 1, "Mount", "Slew: the mount did not answer");
        _alerts.All().ShouldHaveSingleItem().Key.ShouldBe(AlertCatalog.Slew(1));

        _alerts.FailureRead(1, "the mount did not answer");

        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
    }

    [Fact]
    public void It_marks_the_error_from_the_log_that_took_the_place_of_the_page_s_report()
    {
        _alerts.Failed(1, "the port could not be opened");
        _alerts.LogError(new MonitorEntry(
            _time.Now.UtcDateTime, 0, 1, 1, MonitorDevice.Telescope, MonitorCategory.Mount, MonitorType.Error, 1,
            "Connect", "COM9: the port could not be opened"));
        _alerts.All().ShouldHaveSingleItem().Category.ShouldBe("Log");

        _alerts.FailureRead(1, "the port could not be opened");

        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
    }

    // One alert long before, of the same words, is not the telling of this failure: the page's report is.
    [Fact]
    public void An_alert_of_the_same_words_from_long_before_is_left_unread()
    {
        var before = _alerts.Raise(AlertCatalog.Slew(1), AlertSeverity.Error, 1, "Mount", "Slew: no answer");
        _time.Now += AlertService.Together * 2;
        _alerts.Failed(1, "no answer");

        _alerts.FailureRead(1, "no answer");

        _alerts.All().Single(a => a.Id == before.Id).Unread.ShouldBeTrue();
        _alerts.All().Single(a => a.Id != before.Id).Acknowledged.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_s_page_marks_its_own_and_the_server_s_and_a_page_of_no_mount_marks_every_mount_s()
    {
        _alerts.Failed(1, Said);
        _alerts.Failed(2, Said);
        _alerts.Failed(null, Said);

        _alerts.FailureRead(1, Said);

        _alerts.All().Where(a => a.Acknowledged).Select(a => a.Slot).ShouldBe([1, null], ignoreOrder: true);

        _alerts.FailureRead(null, Said);

        _alerts.All().ShouldAllBe(a => a.Acknowledged);
    }

    // A message says the newest of its numbers, and its notice counts them as one.
    [Fact]
    public void The_numbers_in_the_words_do_not_matter()
    {
        _alerts.Failed(1, "Altitude 12.5 is below the limit of 15");
        _alerts.Failed(1, "Altitude 13.1 is below the limit of 15");
        _alerts.All().ShouldHaveSingleItem().Count.ShouldBe(2);

        _alerts.FailureRead(1, "Altitude 12.5 is below the limit of 15");

        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
    }

    // A box that names itself for its page says "all" or a mount's name for what it is about, not its words.
    [Fact]
    public void Words_no_page_told_of_mark_nothing()
    {
        _alerts.Raise(AlertCatalog.Slew(1), AlertSeverity.Error, 1, "Mount", "all is lost");
        _time.Now += AlertService.Together * 2;
        _alerts.Failed(1, "all is not well");

        _alerts.FailureRead(1, "all");
        _alerts.FailureRead(null, "");

        _alerts.All().ShouldAllBe(a => a.Unread);
    }

    [Fact]
    public void The_same_failure_after_its_notice_was_read_or_removed_has_a_new_notice_and_that_is_the_one_marked()
    {
        _alerts.Failed(1, Said);
        _alerts.FailureRead(1, Said);
        _time.Now += TimeSpan.FromMinutes(1);
        _alerts.Failed(1, Said);
        _alerts.All().Select(a => a.Acknowledged).ShouldBe([false, true]);

        _alerts.FailureRead(1, Said);
        _alerts.All().ShouldAllBe(a => a.Acknowledged);

        _alerts.ClearRead();
        _alerts.All().ShouldBeEmpty();
        // The same message still open in another window, and closed there.
        _alerts.FailureRead(1, Said);
        _time.Now += TimeSpan.FromMinutes(1);
        _alerts.Failed(1, Said);
        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();

        _alerts.FailureRead(1, Said);
        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
    }

    // ---- The pages: whether closing marks read -------------------------------------------------------------------

    [Theory]
    [InlineData("mount/2/pec", 2)]
    [InlineData("mount/2", 2)]
    [InlineData("hc/3/actions", 3)]
    [InlineData("settings", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("mount/0", null)]
    [InlineData("mount/x", null)]
    [InlineData("mount/99", null)]
    [InlineData("notices/2", null)]
    public void A_page_s_address_names_its_mount(string? where, int? mount) =>
        PageFailures.MountOf(where).ShouldBe(mount);

    [Theory]
    [InlineData(true)]
    [InlineData(null)]
    public void A_closed_message_is_marked_read_as_the_setting_starts(bool? chosen)
    {
        _alerts.Failed(2, Said);
        using var services = Services(chosen);

        services.Closed("mount/2/pec", Said);

        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();
    }

    [Fact]
    public void With_the_setting_off_a_closed_message_is_left_unread()
    {
        _alerts.Failed(2, Said);
        using var services = Services(false);

        services.Closed("mount/2/pec", Said);

        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();
    }

    [Fact]
    public void A_message_about_something_that_is_not_words_marks_nothing()
    {
        _alerts.Failed(2, "42");
        using var services = Services(true);

        services.Closed("mount/2/pec", 42);
        services.Closed("mount/2/pec", null);
        services.Closed("mount/2/pec", "");

        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();
    }

    // The box itself, with its X pressed. Some pages are told of the closing, to forget what they were saying.
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task The_X_of_a_message_box_marks_its_notice_read_only_where_closing_does(bool marks, bool tellsPage)
    {
        _alerts.Failed(1, Said);
        var told = 0;
        await using var services = Services(marks);
        using var pages = new TestRenderer(services);
        await pages.Show(builder =>
        {
            builder.OpenComponent<Notice>(0);
            builder.AddComponentParameter(1, nameof(Notice.About), Said);
            if (tellsPage)
                builder.AddComponentParameter(
                    2, nameof(Notice.Dismissed), EventCallback.Factory.Create(this, () => { told++; }));
            builder.AddComponentParameter(
                3, nameof(Notice.ChildContent), (RenderFragment)(content => content.AddContent(0, Said)));
            builder.CloseComponent();
        });

        await pages.Fire((await pages.Read()).Elements.Single(e => e.Is("notice-close")));

        pages.Failures.ShouldBeEmpty();
        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBe(marks);
        told.ShouldBe(tellsPage ? 1 : 0);
        // A page that is told takes the box off itself; one that is not has it closed for it.
        if (!tellsPage) (await pages.Read()).Elements.ShouldNotContain(e => e.Is("notice-close"));
    }

    // ---- The messages in the corner -----------------------------------------------------------------------------

    [Fact]
    public void Closing_a_corner_message_marks_its_alert_read_and_the_same_come_again_is_news()
    {
        var corner = new ToastsViewModel(_alerts, _time);
        var first = _alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Critical, null, "Server", "The clock is out");
        corner.Refresh();

        corner.Dismiss(corner.Shown.ShouldHaveSingleItem().Alert.Id, read: true);

        corner.Shown.ShouldBeEmpty();
        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBeTrue();

        _time.Now += TimeSpan.FromMinutes(1);
        _alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Critical, null, "Server", "The clock is out");
        corner.Refresh();

        corner.Shown.ShouldHaveSingleItem().Alert.Id.ShouldNotBe(first.Id);
    }

    [Fact]
    public void With_the_setting_off_closing_a_corner_message_leaves_its_alert_unread_and_the_message_closed()
    {
        var corner = new ToastsViewModel(_alerts, _time);
        _alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Critical, null, "Server", "The clock is out");
        corner.Refresh();

        corner.Dismiss(corner.Shown.ShouldHaveSingleItem().Alert.Id, read: false);
        corner.Refresh();

        corner.Shown.ShouldBeEmpty();
        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();
    }

    // Only what its reader closed has been read.
    [Fact]
    public void An_alert_with_no_message_showing_is_not_marked_read()
    {
        var before = _alerts.Raise(
            AlertCatalog.ServerClock, AlertSeverity.Critical, null, "Server", "The clock is out");
        var corner = new ToastsViewModel(_alerts, _time);
        corner.Refresh();
        corner.Shown.ShouldBeEmpty();

        corner.Dismiss(before.Id, read: true);

        _alerts.All().ShouldHaveSingleItem().Unread.ShouldBeTrue();
    }

    // The corner of a page itself, with the X of its message pressed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_X_of_a_corner_message_marks_its_alert_read_only_where_closing_does(bool marks)
    {
        await using var services = Services(marks, "settings");
        using var pages = new TestRenderer(services);
        await pages.Show(builder =>
        {
            builder.OpenComponent<AlertCentre>(0);
            builder.CloseComponent();
        });
        _alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Critical, null, "Server", "The clock is out");

        // The page takes an alert up when the service tells of it, and four times a second besides.
        var close = await Drawn(pages, CloseOfMessage, "the message in the corner");
        await pages.Fire(close);

        pages.Failures.ShouldBeEmpty();
        _alerts.All().ShouldHaveSingleItem().Acknowledged.ShouldBe(marks);
        (await pages.Read()).Elements.ShouldNotContain(e => e.Is("toast"));
    }

    // The X of the first message: the badge and "more" go to the Notices page instead.
    private static TestRenderer.Element? CloseOfMessage(IReadOnlyList<TestRenderer.Element> page) =>
        page.Any(e => e.Is("toast"))
            ? page.FirstOrDefault(e => e.Name == "button" && e.Handlers.ContainsKey("onclick")
                                       && !e.Is("alert-badge") && !e.Is("toast-more"))
            : null;

    // Waited for by what the page shows, for as long as a busy computer needs.
    private static async Task<TestRenderer.Element> Drawn(
        TestRenderer pages, Func<IReadOnlyList<TestRenderer.Element>, TestRenderer.Element?> find, string what)
    {
        for (var i = 0; i < 600; i++)
        {
            if (find((await pages.Read()).Elements) is { } found) return found;
            await Task.Delay(50);
        }
        pages.Failures.ShouldBeEmpty();
        throw new TimeoutException($"Waited for {what}: {WebUtility.HtmlDecode((await pages.Read()).Html)}");
    }

    // ---- The colour of a message at the foot of a page -----------------------------------------------------------

    // The box of these words on the page of an address, as drawn.
    private async Task<TestRenderer.Element> BoxOf(string words, string where = "mount/1/pec")
    {
        await using var services = Services(true, where);
        using var pages = new TestRenderer(services);
        await pages.Show(builder =>
        {
            builder.OpenComponent<Notice>(0);
            builder.AddComponentParameter(1, nameof(Notice.About), words);
            builder.AddComponentParameter(
                2, nameof(Notice.ChildContent), (RenderFragment)(content => content.AddContent(0, words)));
            builder.CloseComponent();
        });
        return (await pages.Read()).Elements.Single(e => e.Is("notice"));
    }

    // Reported by the owner, 2026-12-28: a message that was red at the foot of the page was amber on the Notices page.
    // A box takes the colour of the notice that tells of it.
    [Fact]
    public async Task A_message_at_the_foot_is_amber_where_its_notice_is_a_warning()
    {
        _alerts.Failed(1, Said);
        Of(Said).Severity.ShouldBe(AlertSeverity.Warning);

        (await BoxOf(Said)).Is("warning").ShouldBeTrue();
    }

    [Theory]
    [InlineData(AlertSeverity.Error)]
    [InlineData(AlertSeverity.Critical)]
    public async Task A_message_at_the_foot_stays_red_where_its_notice_is_red(AlertSeverity severity)
    {
        // Told by an alert before the page told it: the page's own report is not made, and the alert's level is its.
        _alerts.Raise(AlertCatalog.Slew(1), severity, 1, "Mount", Said);
        _alerts.Failed(1, Said);

        var box = await BoxOf(Said);

        box.Is("message").ShouldBeTrue();
        box.Is("warning").ShouldBeFalse();
    }

    [Fact]
    public async Task A_message_that_no_notice_tells_of_keeps_its_own_colour()
    {
        var box = await BoxOf("Disconnect the mount to change these settings.");

        box.Is("warning").ShouldBeFalse();
    }

    [Fact]
    public async Task The_level_goes_by_the_page_s_mount_and_by_words_whatever_their_numbers()
    {
        _alerts.Failed(1, "Test notice 28: a message on the page.");

        (await BoxOf("Test notice 29: a message on the page.")).Is("warning").ShouldBeTrue();
        // Another mount's page has not been told it.
        (await BoxOf("Test notice 28: a message on the page.", "mount/2/pec")).Is("warning").ShouldBeFalse();
    }

    [Fact]
    public void A_warning_message_has_the_amber_of_a_warning_notice()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var css = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "wwwroot", "app.css"));

        var box = Regex.Match(css, @"^\.message\.warning \{([^}]*)\}", RegexOptions.Multiline);
        box.Success.ShouldBeTrue();
        box.Groups[1].Value.ShouldContain("border-left-color: var(--yellow)");
        // The colour of a row on the Notices page that is neither red level.
        Regex.IsMatch(css, @"^\.alert-row \{[^}]*border-left: 4px solid var\(--yellow\)", RegexOptions.Multiline)
            .ShouldBeTrue();
    }

    // ---- The Notices page ----------------------------------------------------------------------------------------

    // Asked for by the owner, 2026-12-27: Unread (N) holds only the unread and Read (N) only the read, and a notice
    // closed on a page is under Read. The list itself, with its notices and its buttons pressed.
    [Fact]
    public async Task On_the_Notices_page_a_notice_clicked_goes_from_Unread_to_Read_and_so_does_one_closed_on_a_page()
    {
        _alerts.Raise(AlertCatalog.Slew(1), AlertSeverity.Error, 1, "Mount", "The slew failed");
        _alerts.Raise(AlertCatalog.ServerClock, AlertSeverity.Error, null, "Server", "The clock is out");
        _alerts.Failed(1, Said);
        var view = new AlertsViewModel(_alerts);
        await using var services = Services(true, "notices");
        using var pages = new TestRenderer(services);
        // Drawn again as the page draws it after each press.
        async Task<IReadOnlyList<TestRenderer.Element>> Draw()
        {
            await pages.Show(builder =>
            {
                builder.OpenComponent<AlertList>(0);
                builder.AddComponentParameter(1, nameof(AlertList.View), view);
                builder.CloseComponent();
            });
            return (await pages.Read()).Elements;
        }
        static List<TestRenderer.Element> Rows(IReadOnlyList<TestRenderer.Element> page) =>
            [.. page.Where(e => e.Is("alert-row"))];
        static string Button(IReadOnlyList<TestRenderer.Element> page, string name) =>
            page.Single(e => e.Is(name)).Inner.Trim();

        var page = await Draw();
        Rows(page).Count.ShouldBe(3);
        (Button(page, "tab-unread"), Button(page, "tab-read")).ShouldBe(("Unread (3)", "Read (0)"));

        // One clicked on the list, and one whose message is closed on its mount's page.
        await pages.Fire(Rows(page).Single(r => r.Inner.Contains("The clock is out")));
        services.Closed("mount/1/pec", Said);
        page = await Draw();

        Rows(page).ShouldHaveSingleItem().Inner.ShouldContain("The slew failed");
        (Button(page, "tab-unread"), Button(page, "tab-read")).ShouldBe(("Unread (1)", "Read (2)"));
        page.Single(e => e.Is("ack-all")).Attributes.ContainsKey("disabled").ShouldBeFalse();

        await pages.Fire(page.Single(e => e.Is("tab-read")));
        page = await Draw();

        pages.Failures.ShouldBeEmpty();
        Rows(page).Count.ShouldBe(2);
        Rows(page).ShouldAllBe(r => r.Is("seen") && !r.Is("unread"));
        Rows(page).ShouldContain(r => r.Inner.Contains(Said));
        Rows(page).ShouldContain(r => r.Inner.Contains("The clock is out"));
        // Nothing is left to mark on the list of the read.
        page.Single(e => e.Is("ack-all")).Attributes.ContainsKey("disabled").ShouldBeTrue();

        await pages.Fire(page.Single(e => e.Is("tab-unread")));
        page = await Draw();

        Rows(page).ShouldHaveSingleItem().Is("unread").ShouldBeTrue();
    }

    // Read rows are in a list of their own, and are not dimmed for being read; one that has ended still is.
    [Fact]
    public void A_read_notice_is_not_dimmed_and_an_ended_one_is()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var css = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "wwwroot", "app.css"));

        css.ShouldContain(".alert-row.resolved { opacity: .65; }");
        Regex.IsMatch(css, """\.alert-row\.seen[^{]*\{[^}]*opacity""").ShouldBeFalse();
    }

    // ---- The setting ---------------------------------------------------------------------------------------------

    private ServerSetup Setup(int port = 5050) => new(_h.Settings, _h.Clock, port, slots: _h.Slots);

    [Fact]
    public void The_settings_page_keeps_the_choice()
    {
        var view = new ServerSettingsViewModel(Setup());
        view.MarkReadOnClose.ShouldBeTrue();

        view.MarkReadOnClose = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.Server.MarkReadOnClose.ShouldBeFalse();
        new ServerSettingsViewModel(Setup()).MarkReadOnClose.ShouldBeFalse();
        // What the pages ask, each time a message is closed.
        var asked = new AlertPreferences(() => false, null, () => _h.Settings.Server.MarkReadOnClose);
        asked.ClosingReads.ShouldBeFalse();
        _h.Settings.UpdateServer(_h.Settings.Server with { MarkReadOnClose = true });
        asked.ClosingReads.ShouldBeTrue();
    }

    // The server itself is not started by a test: what it hands the pages is read from where it is written.
    [Fact]
    public void The_server_hands_the_pages_the_setting_as_it_stands_each_time_they_ask()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var server = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.LocalServer", "Hosting", "Server.cs"));

        Regex.IsMatch(server, """new AlertPreferences\(\s*\(\) => settings\.Server\.ToastWarnings, """
                              + """slot => settings\.GetSlot\(slot\)\.PageNotices,\s*"""
                              + """\(\) => settings\.Server\.MarkReadOnClose\)""").ShouldBeTrue();
    }

    private async Task<string> SettingsPage(SupportTools? support = null)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            server: Setup(port), support: support, alerts: _alerts);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_settings_page_shows_the_tick_as_it_is_set_with_what_it_does_behind_its_help_button(bool on)
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { MarkReadOnClose = on });

        var page = await SettingsPage();

        var section = Regex.Match(
            page, "<section[^>]*>\\s*<h3>Notices, Voice, Beeps, Clock, Tray</h3>.*?</section>",
            RegexOptions.Singleline).Value;
        var box = Regex.Match(section, "<input[^>]*name=\"MarkReadOnClose\"[^>]*>").Value;
        box.ShouldContain("type=\"checkbox\"");
        box.Contains(" checked").ShouldBe(on);
        section.ShouldContain("> Mark notices as Read</label>");
        var tip = Regex.Match(section, "name=\"MarkReadOnClose\"[^>]*>.*?<p>([^<]*)</p>", RegexOptions.Singleline)
            .Groups[1].Value;
        tip.ShouldStartWith("Notices are marked as read when closed on the tab pages.");
        tip.ShouldContain("Unticked, closing a notice only takes it off the page");
        // It comes after the tick for warnings as messages.
        section.IndexOf("name=\"ToastWarnings\"", StringComparison.Ordinal)
            .ShouldBeLessThan(section.IndexOf("name=\"MarkReadOnClose\"", StringComparison.Ordinal));
    }

    // ---- Notices to try it with ---------------------------------------------------------------------------------

    [Fact]
    public void Test_notices_are_one_of_each_kind_and_new_each_time()
    {
        var corner = new ToastsViewModel(_alerts, _time) { Warnings = true };

        var first = TestNotices.Make(_alerts);
        var second = TestNotices.Make(_alerts);

        first.ShouldNotBe(second);
        first.ShouldStartWith("Test notice ");
        var made = _alerts.All();
        made.Count.ShouldBe(6);
        made.ShouldAllBe(a => a.Unread && !a.Quiet && a.Slot == null && a.Count == 1 && !a.Lasting
                              && a.Category == TestNotices.Category && a.Message.StartsWith("Test notice "));
        made.Select(a => a.Severity).Order().ShouldBe(
        [
            AlertSeverity.Warning, AlertSeverity.Warning, AlertSeverity.Error, AlertSeverity.Error,
            AlertSeverity.Critical, AlertSeverity.Critical
        ]);
        made.ShouldAllBe(a => AlertCatalog.Find(a.Key) != null);
        // Nothing of them goes to a phone.
        made.ShouldAllBe(a => AlertGroups.Of(a.Key) == null);
        // Each is a message in the corner: three show, and the rest wait behind them.
        corner.Refresh();
        (corner.Shown.Count, corner.More).ShouldBe((ToastsViewModel.Most, 3));
    }

    [Fact]
    public void The_message_a_test_makes_for_its_page_is_told_and_read_as_a_page_s_own()
    {
        var message = TestNotices.Make(_alerts);
        _alerts.Failed(null, message);
        var told = _alerts.All().Single(a => a.Message == message);
        (told.Quiet, told.Category, told.Unread).ShouldBe((true, "Page", true));

        using var services = Services(true, "settings");
        services.Closed("settings", message);

        Of(message).Acknowledged.ShouldBeTrue();
        _alerts.All().Count(a => a.Unread).ShouldBe(3);
    }

    // So that many messages can be had at the foot of the page at once, to see how they are drawn together. Read
    // from the page as written: it takes a press, which no page fetched by its address can be given.
    [Fact]
    public void Each_press_of_the_test_button_adds_a_message_to_those_still_open_on_the_page()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;
        var page = File.ReadAllText(
            Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "ServerSettings.razor"));

        page.ShouldContain("_testNotices.Add(said);");
        page.ShouldContain("@foreach (var test in _testNotices)");
        page.ShouldContain("Dismissed=\"@(() => _testNotices.Remove(test))\"");
    }

    [Fact]
    public async Task The_button_that_makes_test_notices_shows_only_with_the_developer_options()
    {
        var choices = new SupportChoices(Directory.CreateDirectory(_folder).FullName);
        SupportTools Tools() => new(null, "", null, false, _ => { }, choices);

        (await SettingsPage(Tools())).ShouldNotContain("name=\"TestNotices\"");

        choices.ShowDeveloperOptions = true;
        var page = await SettingsPage(Tools());

        var button = Regex.Match(page, "<button[^>]*name=\"TestNotices\"[^>]*>(.*?)</button>", RegexOptions.Singleline);
        button.Groups[1].Value.Trim().ShouldBe("Make test notices");
        button.Value.ShouldContain("title=\"Makes a critical notice, an error, a warning and a message on this page");
        // Offered beside the developer's tick, and nothing is made by the page being opened.
        page.IndexOf("name=\"ShowDeveloperOptions\"", StringComparison.Ordinal)
            .ShouldBeLessThan(page.IndexOf("name=\"TestNotices\"", StringComparison.Ordinal));
        _alerts.All().ShouldBeEmpty();
    }
}
