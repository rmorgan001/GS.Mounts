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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Client watchdog card of a slot's setup, and the line it adds to the state bar.</summary>
public sealed class WatchdogPageTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel View() => new(Setup, 1);

    [Fact]
    public void The_defaults_are_shown()
    {
        var view = View();

        view.WatchdogOn.ShouldBeFalse();
        view.WatchdogTimeout.ShouldBe("10");
        view.WatchdogGone.ShouldBe("30");
        view.WatchdogAction.ShouldBe(GoneAction.Park);
        view.WatchdogWarn.ShouldBe("5");
        view.WatchdogUi.ShouldBeTrue();
        view.WatchdogProcesses.ShouldBeTrue();
    }

    [Fact]
    public void Phone_access_is_off_to_start_with_and_is_kept_when_saved()
    {
        var view = View();
        view.PhoneAccess.ShouldBeFalse();
        _h.Settings.GetSlot(1).PhoneAccess.ShouldBeFalse();

        view.PhoneAccess = true;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).PhoneAccess.ShouldBeTrue();
        View().PhoneAccess.ShouldBeTrue();
        _h.Settings.GetSlot(2).PhoneAccess.ShouldBeFalse();
    }

    [Fact]
    public void Saving_keeps_the_values()
    {
        var view = View();
        view.WatchdogOn = true;
        view.WatchdogTimeout = "20";
        view.WatchdogGone = "45";
        view.WatchdogAction = GoneAction.StopTracking;
        view.WatchdogWarn = "10";
        view.WatchdogUi = false;
        view.WatchdogProcesses = false;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Watchdog.ShouldBe(new WatchdogSettings
        {
            On = true, MoveAxisTimeoutSeconds = 20, GoneMinutes = 45, GoneAction = GoneAction.StopTracking,
            WarnMinutes = 10, UiCountsAsPresence = false, WatchProcesses = false
        });
        View().WatchdogGone.ShouldBe("45");
    }

    [Fact]
    public void The_gone_time_can_be_turned_off_by_leaving_it_empty()
    {
        var view = View();
        view.WatchdogGone = "";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Watchdog.GoneMinutes.ShouldBeNull();
        View().WatchdogGone.ShouldBe("");
    }

    [Theory]
    [InlineData("2", "30", "5", "MoveAxis")]
    [InlineData("10", "3", "0", "5 to 240")]
    [InlineData("10", "30", "30", "warning")]
    [InlineData("ten", "30", "5", "MoveAxis")]
    public void A_bad_number_is_refused_with_the_reason(string timeout, string gone, string warn, string mentions)
    {
        var view = View();
        view.WatchdogTimeout = timeout;
        view.WatchdogGone = gone;
        view.WatchdogWarn = warn;

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain(mentions, Case.Insensitive);
        _h.Settings.GetSlot(1).Watchdog.ShouldBe(new WatchdogSettings());
    }

    [Fact]
    public async Task A_setup_page_has_the_card()
    {
        var page = await Page();

        page.ShouldContain("data-card=\"watchdog\"");
    }

    private async Task<string> Page()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));
    }

    [Fact]
    public async Task The_state_line_names_the_clients_once_one_has_called()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true } });
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        var before = await Mount();
        before.ShouldNotContain("data-watchdog=\"clients\"");

        telescope.Connected = true;
        var page = await Mount();

        page.ShouldContain("data-watchdog=\"clients\"");
        page.ShouldContain("s ago");
        page.ShouldNotContain("data-watchdog=\"acting\"");
        GC.KeepAlive(telescope);
    }

    private async Task<string> Mount()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor,
            new CircuitTracker(_h.Clock), setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));
    }

    [Fact]
    public void The_panel_reports_the_watchdog_line_while_connected_and_nothing_otherwise()
    {
        var panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory());
        panel.Read().Watchdog.ShouldBeNull();
    }

    [Fact]
    public void Keep_going_counts_as_web_ui_activity()
    {
        _h.Configure(1, s => s with { Watchdog = new WatchdogSettings { On = true } });
        var telescope = new Com.Telescope1(new Com.ComContext(
            new Hosting.ServerLifetime(_h.Clock, false, () => false, () => null, () => { }),
            _h.Slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;
        var panel = new MountPanel(_h.Session(1), _h.Settings, new PulseHistory());
        var watchdog = _h.Session(1).Watchdog.ShouldNotBeNull();
        watchdog.LastUiTouch.ShouldBe(0);

        panel.KeepGoing();

        watchdog.LastUiTouch.ShouldBeGreaterThan(0);
        var line = panel.Read().Watchdog.ShouldNotBeNull();
        line.Clients.ShouldNotBeEmpty();
        line.ActingInSeconds.ShouldBeNull();
        GC.KeepAlive(telescope);
    }
}
