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
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            Language = "fr-FR", KestrelPort = 6000,
            Logging = new() { Types = [MonitorType.Data], StartMonitor = true, LogSession = false }
        });

        var view = new ServerSettingsViewModel(Setup);

        view.Language.ShouldBe("fr-FR");
        view.Port.ShouldBe("6000");
        view.Languages.ShouldBe(["en-US", "de-DE", "fr-FR", "it-IT", "zh-CN"]);
        view.Has(MonitorType.Data).ShouldBeTrue();
        view.Has(MonitorType.Error).ShouldBeFalse();
        view.StartMonitor.ShouldBeTrue();
        view.LogSession.ShouldBeFalse();
    }

    [Fact]
    public void Saves_the_choices_and_keeps_what_the_page_does_not_edit()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { AccessCodeHash = "hash" });
        var view = new ServerSettingsViewModel(Setup) { Language = "de-DE", LogPolls = true };
        view.Set(MonitorDevice.Ui, true);
        view.Set(MonitorDevice.Server, false);
        view.Set(MonitorCategory.Alignment, true);
        view.Set(MonitorType.Debug, true);

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.Server;
        saved.Language.ShouldBe("de-DE");
        saved.AccessCodeHash.ShouldBe("hash");
        saved.Logging.LogPolls.ShouldBeTrue();
        saved.Logging.Devices.ShouldBe([MonitorDevice.Telescope, MonitorDevice.Ui], ignoreOrder: true);
        saved.Logging.Categories.ShouldContain(MonitorCategory.Alignment);
        saved.Logging.Types.ShouldContain(MonitorType.Debug);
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
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), server: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("/settings");

        page.ShouldContain("Web port");
        page.ShouldContain("restart");
        page.ShouldContain("Monitor");
        page.ShouldContain("href=\"settings\"");
    }
}
