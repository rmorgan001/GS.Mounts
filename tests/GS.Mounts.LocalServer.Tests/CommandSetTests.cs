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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.Drivers.Tests.SkyWatcher;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The advanced or basic command set of a Sky-Watcher mount, chosen in its own card.</summary>
public sealed class CommandSetTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly FakeSkyWatcher _mount = new();
    private readonly SlotManager _slots;

    public CommandSetTests()
    {
        _slots = new SlotManager(_h.Services with { Drivers = [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_mount)] });
        _h.Settings.Save(SessionHarness.Simulated(6) with { DriverId = "SkyWatcher" });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private SlotSetup Service() => new(_slots, _h.Settings, [.. _h.Services.Drivers, new FakeSkyWatcherFactory(_mount)]);

    private SlotSetupViewModel View() => new(Service(), 6);

    private void OldFirmware()
    {
        foreach (var axis in new[] { _mount.Axis1, _mount.Axis2 }) (axis.VersionMajor, axis.VersionMinor) = (2, 0x10);
    }

    [Fact]
    public async Task The_mount_type_and_encoders_are_on_the_mount_card()
    {
        var view = View();
        // Nothing is left for a dialog: the hemisphere is the site's.
        view.DialogFields.ShouldBeEmpty();
        view.PageFields.Select(f => f.Key).ShouldBe(["mountType", "encoders"]);

        var (card, page) = await Served();

        page.ShouldNotContain("Sky-Watcher driver settings");
        card.ShouldContain("Mount type");
        card.ShouldContain("name=\"mountType\"");
        card.ShouldContain("name=\"encoders\"");
        // Saved with the rest of the page.
        view.Fields["encoders"] = "True";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(6).DriverSettings["encoders"]!.GetValue<bool>().ShouldBeTrue();
    }

    private bool? Saved => _h.Settings.GetSlot(6).DriverSettings?["advancedCommandSet"]?.GetValue<bool>();

    private bool Sent(string prefix)
    {
        lock (_mount.Received) return _mount.Received.Any(c => c.StartsWith(prefix, StringComparison.Ordinal));
    }

    private async Task<(string Card, string Page)> Served()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), setup: Service());
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/6/setup"));
        return (Regex.Match(page, "<div class=\"cards settings\"[^>]*>.*?<section[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .Groups[1].Value, page);
    }

    private static (string Attributes, string Choices) Select(string card)
    {
        var select = Regex.Match(card, "<select name=\"CommandSet\"([^>]*)>(.*?)</select>", RegexOptions.Singleline);
        select.Success.ShouldBeTrue(card);
        return (select.Groups[1].Value, select.Groups[2].Value);
    }

    private static string Option(string choices, string value) =>
        Regex.Match(choices, $"<option value=\"{value}\"[^>]*>[^<]*</option>").Value;

    [Fact]
    public async Task The_mount_s_card_offers_both_sets_with_the_advanced_one_chosen()
    {
        var (card, page) = await Served();

        var (attributes, choices) = Select(card);
        card.ShouldContain("Command set");
        attributes.ShouldContain("value=\"True\"");
        Option(choices, "True").ShouldContain(">Advanced<");
        Option(choices, "True").ShouldNotContain("disabled");
        Option(choices, "False").ShouldContain(">Basic<");
        // Only there: not among the driver's other settings as well.
        Regex.Matches(page, ">Command set").Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_driver_without_command_sets_offers_no_choice()
    {
        _h.Settings.Save(SessionHarness.Simulated(6));

        (await Served()).Card.ShouldNotContain("Command set");
    }

    [Fact]
    public void The_basic_set_chosen_is_saved_and_used_although_the_firmware_has_the_advanced_one()
    {
        var view = View();
        view.CommandSet = "False";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Saved.ShouldBe(false);

        _slots[6].Connect(1);

        var connected = View();
        connected.CommandSet.ShouldBe("False");
        connected.AdvancedUnsupported.ShouldBeFalse();
        SessionHarness.Until(() => Sent(":j1"), "a poll");
        Sent(":X").ShouldBeFalse();
    }

    [Fact]
    public void A_firmware_with_the_advanced_set_uses_it_unless_told_otherwise()
    {
        _slots[6].Connect(1);

        var view = View();

        view.CommandSet.ShouldBe("True");
        view.AdvancedUnsupported.ShouldBeFalse();
        SessionHarness.Until(() => Sent(":X"), "an advanced command");
    }

    [Fact]
    public void A_firmware_without_the_advanced_set_shows_the_basic_one_and_keeps_the_saved_choice()
    {
        OldFirmware();
        var view = View();
        view.CommandSet.ShouldBe("True");

        _slots[6].Connect(1);
        view.RefreshConnected().ShouldBeTrue();

        view.AdvancedUnsupported.ShouldBeTrue();
        view.FirmwareVersion.ShouldBe("2.16");
        view.CommandSet.ShouldBe("False");
        view.CommandSet = "True";
        view.CommandSet.ShouldBe("False");
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Saved.ShouldBeNull();
        Sent(":X").ShouldBeFalse();

        _slots[6].Disconnect(1);
        view.RefreshConnected().ShouldBeTrue();

        view.AdvancedUnsupported.ShouldBeFalse();
        view.CommandSet.ShouldBe("True");
    }

    [Fact]
    public async Task The_page_says_why_the_advanced_set_cannot_be_chosen()
    {
        OldFirmware();
        _slots[6].Connect(1);

        var (card, _) = await Served();

        var (attributes, choices) = Select(card);
        attributes.ShouldContain("value=\"False\"");
        attributes.ShouldContain("disabled");
        Option(choices, "True").ShouldContain("disabled");
        card.ShouldContain("Firmware 2.16 does not support the advanced command set.");
    }

    [Fact]
    public async Task The_page_says_which_setting_the_connected_mount_does_not_support()
    {
        const string said = "This mount does not support this setting.";
        _mount.FullCurrentUnknown = true;
        var view = View();
        view.Fields["fullCurrent"] = "True";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        var field = view.AdvancedFields.Single(f => f.Key == "fullCurrent");
        view.Unsupported(field).ShouldBeFalse();
        (await Served()).Page.ShouldNotContain(said);

        _slots[6].Connect(1);
        view.RefreshConnected().ShouldBeTrue();

        view.AdvancedFields.Where(view.Unsupported).ShouldBe([field]);
        var page = (await Served()).Page;
        Regex.Matches(page, Regex.Escape(said)).Count.ShouldBe(1);
        // Dimmed with its name, and no other is.
        Regex.Matches(page, "<label class=\"unsupported\"[^>]*>([^<]*)").ShouldHaveSingleItem().Groups[1].Value.Trim().ShouldBe("Full current at low speed");
        page.IndexOf(said, StringComparison.Ordinal).ShouldBeGreaterThan(page.IndexOf("name=\"fullCurrent\"", StringComparison.Ordinal));

        _slots[6].Disconnect(1);
        view.RefreshConnected().ShouldBeTrue();

        view.Unsupported(field).ShouldBeFalse();
    }

    [Fact]
    public void Resetting_the_driver_s_dialog_leaves_the_command_set_alone()
    {
        var view = View();
        view.CommandSet = "False";

        view.ResetPart(SetupPart.Driver);

        view.CommandSet.ShouldBe("False");
    }
}
