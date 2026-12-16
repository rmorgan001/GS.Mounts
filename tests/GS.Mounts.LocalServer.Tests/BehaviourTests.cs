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
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// GSServer's choices about asking first, keys while slewing and the altazimuth update, kept for each mount:
/// the park, home and connect questions, direction keys during a go to, and how often an altazimuth mount is told
/// where to go.
/// </summary>
public sealed class BehaviourTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void The_usual_choices_are_GSServer_s()
    {
        var slot = new SlotSettings { Slot = 1 };

        (slot.ConfirmPark, slot.ConfirmFindHome, slot.HomeWarning, slot.DisableKeysOnGoTo, slot.AltAzIntervalMs)
            .ShouldBe((true, true, true, false, 2500));
    }

    [Fact]
    public void An_altazimuth_mount_is_told_where_to_go_as_often_as_chosen()
    {
        var options = PointingOptionsFactory.From(
            SessionHarness.Simulated(1) with { AltAzIntervalMs = 1000 }, AlignmentMode.AltAz, new MountCapabilities());

        options.AltAzInterval.ShouldBe(TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(99, false)]
    [InlineData(100, true)]
    [InlineData(10000, true)]
    [InlineData(10001, false)]
    public void The_interval_is_100_to_10000_milliseconds(int interval, bool allowed)
    {
        SettingsValidator.Check(new SlotSettings { Slot = 1, AltAzIntervalMs = interval })
            .Any(p => p.Path == "altAzIntervalMs").ShouldBe(!allowed);
    }

    [Fact]
    public void The_setup_page_keeps_them()
    {
        var view = Setup();
        view.ConfirmPark.ShouldBeTrue();

        (view.ConfirmPark, view.ConfirmFindHome, view.HomeWarning, view.DisableKeysOnGoTo) = (false, false, false, true);
        view.AltAzInterval = "1500";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        (saved.ConfirmPark, saved.ConfirmFindHome, saved.HomeWarning, saved.DisableKeysOnGoTo, saved.AltAzIntervalMs)
            .ShouldBe((false, false, false, true, 1500));
        Setup().AltAzInterval.ShouldBe("1500");
    }

    [Fact]
    public void An_interval_that_is_not_a_whole_number_is_refused()
    {
        var view = Setup();
        view.AltAzInterval = "often";

        view.Save().ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Altazimuth update");
    }

    [Fact]
    public void The_panel_tells_the_pages_the_choices()
    {
        _h.Configure(1, s => s with { ConfirmPark = false, DisableKeysOnGoTo = true });

        var choices = Directory.Panel(1).Read().Choices.ShouldNotBeNull();

        (choices.ConfirmPark, choices.ConfirmFindHome, choices.HomeWarning, choices.DisableKeysOnGoTo)
            .ShouldBe((false, true, true, true));
    }

    // A go to under way, a little way from where the mount points.
    private MountDashboardViewModel Slewing(bool disableKeys)
    {
        _h.Configure(1, s => s with { DisableKeysOnGoTo = disableKeys });
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.ConnectCommand.Execute(null);
        view.ToggleTrackingCommand.Execute(null);
        view.OpenGoTo();
        var at = view.State.Snapshot.ShouldNotBeNull().RaDec;
        view.TargetRightAscension = ((at.RightAscensionHours + 23.8) % 24).ToString(CultureInfo.CurrentCulture);
        view.TargetDeclination = 70.ToString(CultureInfo.CurrentCulture);
        view.ConfirmSlew();
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    private static readonly (Axis Axis, int Sign)[] East = [(Axis.Axis1, 1)];

    [Fact]
    public async Task The_pad_does_nothing_during_a_go_to_when_keys_are_disabled()
    {
        var view = Slewing(true);

        view.KeysDisabled.ShouldBeTrue();
        await view.Press(East);

        view.State.Snapshot.ShouldNotBeNull().Slew.ShouldBe(SlewState.RaDec);
    }

    [Fact]
    public async Task The_pad_takes_over_a_go_to_when_keys_are_not_disabled()
    {
        var view = Slewing(false);

        view.KeysDisabled.ShouldBeFalse();
        await view.Press(East);
        await view.Release(East);

        view.State.Snapshot.ShouldNotBeNull().Slew.ShouldNotBe(SlewState.RaDec);
    }

    [Fact]
    public void Keys_are_never_disabled_while_the_mount_is_not_slewing()
    {
        _h.Configure(1, s => s with { DisableKeysOnGoTo = true });
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.ConnectCommand.Execute(null);

        view.KeysDisabled.ShouldBeFalse();
    }

    private async Task<string> Page(string address)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(address));
    }

    private static bool Asks(string page, string button) =>
        Regex.IsMatch(page, "<button[^>]*class=\"[^\"]*\\basks\\b[^\"]*\"[^>]*>" + button + "</button>");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Park_and_find_home_ask_first_when_chosen(bool ask)
    {
        _h.Configure(1, s => s with { ConfirmPark = ask, ConfirmFindHome = ask });
        _h.Slots[1].Connect(1);

        var page = await Page("/mount/1");

        Asks(page, "Park").ShouldBe(ask);
        Asks(page, "Find home").ShouldBe(ask);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Connecting_always_asks_and_about_the_home_position_when_chosen(bool warn)
    {
        _h.Configure(1, s => s with { HomeWarning = warn });

        Asks(await Page("/mount/1/setup"), "Connect").ShouldBeTrue();
        ConnectQuestion.Key(new MountDashboardViewModel(Directory.Panel(1)).State.Choices)
            .ShouldBe(warn ? "ConnectAsk" : "ConfirmConnect");
    }

    [Fact]
    public async Task The_setup_page_has_a_card_for_them()
    {
        _h.Configure(1);

        var page = await Page("/mount/1/setup");

        var card = Regex.Match(page, "<section data-card=\"prompts\"[^>]*>(.*?)</section>", RegexOptions.Singleline).Value;
        card.ShouldContain("<h3>Prompts and keys</h3>");
        foreach (var name in new[] { "confirmPark", "confirmFindHome", "homeWarning", "disableKeysOnGoTo" })
            card.ShouldContain($"name=\"{name}\"");
        Regex.IsMatch(page, "<input[^>]*name=\"altAzInterval\"").ShouldBeTrue();
    }
}