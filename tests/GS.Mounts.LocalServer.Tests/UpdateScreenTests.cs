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
using GS.Mounts.Abstractions.Updates;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Overview's row of buttons and the Updates group of Server Settings (docs/specs/update-check.md).</summary>
public sealed class UpdateScreenTests : IDisposable
{
    private sealed class FakeUpdates : IUpdates
    {
        public UpdateState State { get; } = new() { Running = "1.4.2", Enabled = true };
        public int Checks;
        public Task CheckNowAsync()
        {
            Checks++;
            return Task.CompletedTask;
        }
        public void Skip() => State.Available = null;
        public void ClearSkip() => State.Skipped = null;
    }

    private static UpdateRelease Release(bool pre = false) => new(
        pre ? "v1.6.0-beta.1" : "v1.5.0", pre ? "1.6.0-beta.1" : "1.5.0", pre, new DateTimeOffset(2026, 12, 17, 0, 0, 0, TimeSpan.Zero),
        "https://github.com/rmorgan001/GS.Mounts/releases/tag/v1.5.0", "GreenSwamp Mounts 1.5.0", "- fixed", "GSMounts-1.5.0Setup.exe");

    private readonly SessionHarness _h = new();
    private readonly FakeUpdates _updates = new();

    public void Dispose() => _h.Dispose();

    private async Task<(WebUiHost Host, HttpClient Client)> Start(bool withUpdates = true, bool withSupport = true)
    {
        _h.Configure(1);
        var port = TestPort.Next();
        var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers),
            server: new ServerSetup(_h.Settings, _h.Clock, port, slots: _h.Slots),
            support: withSupport ? new SupportTools(null, "", null, false, _ => { }, new SupportChoices(Path.GetTempPath())) : null,
            updates: withUpdates ? _updates : null);
        return (host, new HttpClient { BaseAddress = host.Address });
    }

    private static async Task<string> Overview(HttpClient client) => WebUtility.HtmlDecode(await client.GetStringAsync(""));

    [Fact]
    public async Task The_top_of_the_Overview_has_the_wizard_the_check_the_support_package_and_the_website_each_with_an_icon()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = await Overview(client);

        var actions = page[page.IndexOf("overview-actions", StringComparison.Ordinal)..];
        actions = actions[..actions.IndexOf("<table", StringComparison.Ordinal)];
        foreach (var icon in new[] { "icon wizard", "icon update", "icon package", "icon globe" }) actions.ShouldContain(icon);
        actions.ShouldContain("wizard-button");
        actions.ShouldContain("update-check");
        actions.ShouldContain("support-package");
        actions.ShouldContain("href=\"https://greenswamp.org\"");
        actions.ShouldContain("target=\"_blank\"");
        actions.ShouldContain("rel=\"noopener noreferrer\"");
        // The order of the row: wizard, update check, support package, website.
        var at = new[] { "wizard-button", "update-check", "support-package", "greenswamp.org" }
            .Select(t => actions.IndexOf(t, StringComparison.Ordinal)).ToList();
        at.ShouldBe([.. at.Order()]);
        actions.ShouldNotContain("update-available");
    }

    [Fact]
    public async Task A_newer_release_shows_Update_available_with_a_dot_and_a_pre_release_shows_it_without()
    {
        _updates.State.Available = Release();
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = await Overview(client);
        page.ShouldContain("Update available: 1.5.0");
        page.ShouldContain("GS.Mounts 1.5.0 is available (you have 1.4.2)");
        page.ShouldContain("update-dot");

        _updates.State.Available = Release(pre: true);
        page = await Overview(client);
        page.ShouldContain("Update available: 1.6.0-beta.1");
        page.ShouldContain("Pre-release available: GS.Mounts 1.6.0-beta.1 (you have 1.4.2)");
        page.ShouldNotContain("update-dot");
    }

    [Fact]
    public async Task The_popover_is_closed_until_it_is_asked_for()
    {
        _updates.State.Available = Release();
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        (await Overview(client)).ShouldNotContain("update-popover");
    }

    [Fact]
    public async Task With_the_check_off_there_is_no_check_and_no_update_but_the_other_buttons_stay()
    {
        _updates.State.Enabled = false;
        _updates.State.Available = Release();
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = await Overview(client);

        page.ShouldNotContain("update-check");
        page.ShouldNotContain("update-available");
        page.ShouldContain("wizard-button");
        page.ShouldContain("greenswamp.org");
    }

    [Fact]
    public async Task Without_a_check_or_a_support_tool_those_buttons_are_not_there()
    {
        var (host, client) = await Start(withUpdates: false, withSupport: false);
        await using var _ = host;
        using var __ = client;

        var page = await Overview(client);

        page.ShouldNotContain("update-check");
        page.ShouldNotContain("support-package");
        page.ShouldContain("greenswamp.org");
    }

    [Fact]
    public async Task The_support_package_button_is_off_when_nothing_can_be_copied()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = await Overview(client);
        var button = page[page.IndexOf("support-package", StringComparison.Ordinal)..];
        button = button[..button.IndexOf("</button>", StringComparison.Ordinal)];

        button.ShouldContain("disabled");
        button.ShouldContain("Not available while using support data or simulating all mounts.");
    }

    [Fact]
    public async Task Server_Settings_has_the_Updates_group_with_the_check_on_and_nothing_skipped()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("settings"));
        var group = page[page.IndexOf("data-card=\"updates\"", StringComparison.Ordinal)..];
        group = group[..group.IndexOf("</section>", StringComparison.Ordinal)];

        group.ShouldContain("Updates");
        group.ShouldMatch("name=\"CheckUpdates\"[^>]*checked");
        group.ShouldNotMatch("name=\"IncludePreReleases\"[^>]*checked");
        group.ShouldContain("Skipped version");
        group.ShouldContain("None");
        group.ShouldContain("Not checked yet");
        group.ShouldNotContain(">Clear<");
    }

    [Fact]
    public async Task A_skipped_version_and_the_last_result_show_with_a_Clear_button()
    {
        _updates.State.Skipped = "1.5.0";
        _updates.State.Outcome = UpdateOutcome.Failed;
        _updates.State.Detail = "timeout";
        _updates.State.LastChecked = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("settings"));
        var group = page[page.IndexOf("data-card=\"updates\"", StringComparison.Ordinal)..];
        group = group[..group.IndexOf("</section>", StringComparison.Ordinal)];

        group.ShouldContain("1.5.0");
        group.ShouldContain(">Clear<");
        group.ShouldContain("Failed: timeout");
    }

    [Fact]
    public async Task A_developer_build_shows_the_check_button_off_with_the_reason()
    {
        _updates.State.Enabled = false;
        _updates.State.DeveloperBuild = true;
        _updates.State.Available = Release();
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = await Overview(client);
        var button = page[page.IndexOf("update-check", StringComparison.Ordinal)..];
        button = button[..button.IndexOf("</button>", StringComparison.Ordinal)];

        button.ShouldContain("disabled");
        button.ShouldContain("Updates are not checked in a developer build.");
        button.ShouldContain("icon update");
        page.ShouldNotContain("update-available");
    }

    [Fact]
    public async Task The_quick_start_button_opens_a_window_of_its_own_next_to_the_website()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = await Overview(client);
        var actions = page[page.IndexOf("overview-actions", StringComparison.Ordinal)..];
        actions = actions[..actions.IndexOf("<table", StringComparison.Ordinal)];

        actions.ShouldContain("quick-start");
        actions.ShouldContain("icon start");
        actions.ShouldContain("Quick start guide");
        actions.ShouldContain("href=\"quickstart\"");
        actions.ShouldContain("target=\"gs-mounts-quickstart\"");
        actions.ShouldContain("window.open(this.href, this.target, 'popup,");
        actions.IndexOf("quick-start", StringComparison.Ordinal).ShouldBeGreaterThan(actions.IndexOf("greenswamp.org", StringComparison.Ordinal));
        page.ShouldNotContain("quick-start-steps");
    }

    [Fact]
    public async Task The_quick_start_window_has_the_five_steps_and_no_menu()
    {
        var (host, client) = await Start();
        await using var _ = host;
        using var __ = client;

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("quickstart"));

        page.ShouldContain("Quick start");
        page.ShouldContain("data-popout-size");
        page.ShouldContain("On the Overview page, press Setup wizard");
        page.ShouldContain("ASCOM.GS.Mount1.Telescope");
        page.ShouldContain("park the mount and disconnect it");
        System.Text.RegularExpressions.Regex.Matches(page, "<li>").Count.ShouldBe(5);
        page.ShouldNotContain("overview-actions");
    }

    [Fact]
    public void The_switches_are_saved_with_the_other_server_settings()
    {
        var setup = new ServerSetup(_h.Settings, _h.Clock, 5050, slots: _h.Slots);
        var view = new ServerSettingsViewModel(setup);
        (view.CheckUpdates, view.IncludePreReleases).ShouldBe((true, false));

        view.CheckUpdates = false;
        view.IncludePreReleases = true;
        view.Save().ShouldBeTrue();

        var saved = _h.Settings.Server.Updates;
        (saved.CheckDaily, saved.IncludePreReleases).ShouldBe((false, true));
    }
}
