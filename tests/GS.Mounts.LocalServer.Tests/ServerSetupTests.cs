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
using System.Net.Sockets;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The server settings page (spec section 13.1).</summary>
public sealed class ServerSetupTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private ServerSetup Setup => new(_h.Settings, _h.Clock, listeningPort: 5050);

    [Fact]
    public void Shows_what_is_saved()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { Language = "fr-FR", KestrelPort = 6000 });

        var view = new ServerSettingsViewModel(Setup);

        view.Language.ShouldBe("fr-FR");
        view.Port.ShouldBe("6000");
        view.Languages.ShouldBe(["en-US", "de-DE", "fr-FR", "it-IT", "zh-CN"]);
    }

    [Fact]
    public void Saves_the_choices_and_keeps_what_the_page_does_not_edit()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            AccessCodeHash = "hash", Logging = new() { LogMonitor = true }
        });
        var view = new ServerSettingsViewModel(Setup) { Language = "de-DE" };

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.Server;
        saved.Language.ShouldBe("de-DE");
        saved.AccessCodeHash.ShouldBe("hash");
        saved.Logging.LogMonitor.ShouldBeTrue();
    }

    // ---- The monitor, in a dialog on the logs page -----------------------------------------------------

    [Fact]
    public void The_monitor_s_dialog_shows_what_is_saved()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            Logging = new() { Types = [MonitorType.Data], StartMonitor = true, LogSession = false }
        });

        var view = new MonitorSettingsViewModel(Setup);

        view.Has(MonitorType.Data).ShouldBeTrue();
        view.Has(MonitorType.Error).ShouldBeFalse();
        view.StartMonitor.ShouldBeTrue();
        view.LogSession.ShouldBeFalse();
    }

    [Fact]
    public void The_monitor_s_dialog_saves_its_own_choices_and_nothing_else()
    {
        var view = new MonitorSettingsViewModel(Setup) { LogMonitor = true };
        view.Set(MonitorDevice.Ui, true);
        view.Set(MonitorDevice.Server, false);
        view.Set(MonitorCategory.Alignment, true);
        view.Set(MonitorType.Debug, true);
        // Saved elsewhere while the dialog was open.
        _h.Settings.UpdateServer(_h.Settings.Server with { Language = "it-IT" });

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.Server;
        saved.Language.ShouldBe("it-IT");
        saved.Logging.LogMonitor.ShouldBeTrue();
        saved.Logging.Devices.ShouldBe([MonitorDevice.Telescope, MonitorDevice.Ui], ignoreOrder: true);
        saved.Logging.Categories.ShouldContain(MonitorCategory.Alignment);
        saved.Logging.Types.ShouldContain(MonitorType.Debug);
    }

    [Fact]
    public void Cancelling_the_dialog_puts_its_boxes_back()
    {
        var view = new MonitorSettingsViewModel(Setup);
        var logged = view.LogMonitor;
        view.LogMonitor = !logged;
        view.Set(MonitorType.Debug, true);

        view.Load();

        view.LogMonitor.ShouldBe(logged);
        view.Has(MonitorType.Debug).ShouldBeFalse();
    }

    // The session log is written whatever is ticked under devices, categories and types: it needs its own box only.
    [Fact]
    public void Resetting_the_monitor_s_dialog_leaves_only_what_the_session_log_needs()
    {
        var view = new MonitorSettingsViewModel(Setup) { StartMonitor = true, LogMonitor = true, LogSession = false };
        view.Set(MonitorType.Data, true);

        view.Reset();

        (view.LogSession, view.StartMonitor, view.LogMonitor).ShouldBe((true, false, false));
        Enum.GetValues<MonitorDevice>().Where(view.Has).ShouldBeEmpty();
        Enum.GetValues<MonitorCategory>().Where(view.Has).ShouldBeEmpty();
        Enum.GetValues<MonitorType>().Where(view.Has).ShouldBeEmpty();
        // The boxes only, until they are saved.
        _h.Settings.Server.Logging.Types.ShouldNotBeEmpty();
        view.Save().ShouldBeTrue(view.ErrorMessage);
        var saved = _h.Settings.Server.Logging;
        (saved.LogSession, saved.StartMonitor, saved.LogMonitor).ShouldBe((true, false, false));
        (saved.Devices.Count, saved.Categories.Count, saved.Types.Count).ShouldBe((0, 0, 0));
    }

    [Fact]
    public async Task The_logs_page_holds_the_monitor_s_dialog_closed()
    {
        var port = TestPort.Next();
        var folder = Directory.CreateTempSubdirectory("gsm-mon-").FullName;
        try
        {
            using var monitor = new Infrastructure.Logging.MountMonitor(folder, _h.Clock, new MonitorSettings());
            await using var host = await WebUiHost.StartAsync(
                port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
                server: Setup, logs: new LogSource(monitor, folder));
            using var client = new HttpClient { BaseAddress = host.Address };

            var page = WebUtility.HtmlDecode(await client.GetStringAsync("/logs"));

            page.ShouldContain("class=\"confirm-backdrop setup-dialog closed\"");
            foreach (var words in new[] { "Monitor</button>", "Devices", "Categories", "Types", "Alignment", "Reset</button>" })
                page.ShouldContain(words);
            page.ShouldNotContain("href=\"settings\">Settings</a></div>");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("70000")]
    [InlineData("web")]
    public void A_port_that_cannot_be_used_is_reported_and_nothing_saved(string port)
    {
        var view = new ServerSettingsViewModel(Setup) { Port = port, Language = "de-DE" };

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNullOrWhiteSpace();
        _h.Settings.Server.Language.ShouldBe("en-US");
    }

    [Fact]
    public void A_new_port_waits_for_a_restart()
    {
        var view = new ServerSettingsViewModel(Setup);
        view.RestartNeeded.ShouldBeFalse();

        view.Port = "6001";
        view.Save().ShouldBeTrue();

        view.RestartNeeded.ShouldBeTrue();
        new ServerSettingsViewModel(Setup).RestartNeeded.ShouldBeTrue();
    }

    [Fact]
    public void The_clock_is_shown_with_its_difference_from_Windows()
    {
        var status = Setup.Clock();

        (status.Utc - DateTime.UtcNow).Duration().ShouldBeLessThan(TimeSpan.FromSeconds(1));
        status.Offset.Duration().ShouldBeLessThan(TimeSpan.FromMilliseconds(100));
    }

    [Fact]
    public async Task The_page_is_served_and_says_what_needs_a_restart()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("/settings");

        page.ShouldContain("Web port");
        page.ShouldContain("restart");
        page.ShouldNotContain("Categories");
        page.ShouldNotContain("<h3>Monitor</h3>");
        page.ShouldContain("href=\"settings\"");
    }
}
