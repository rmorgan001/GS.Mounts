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
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The Can properties are a section of each mount's setup, for every driver; the simulator's mount type is on the
/// mount card.
/// </summary>
public sealed class CanSettingsTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    [Fact]
    public void A_switch_the_simulator_kept_in_an_earlier_build_shows_in_the_section_and_is_dropped_on_saving()
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new System.Text.Json.Nodes.JsonObject { ["capabilities"] = new System.Text.Json.Nodes.JsonObject { ["canPark"] = false } }
        });
        var view = Setup();

        view.CanFlags[nameof(MountCapabilities.CanPark)].ShouldBeFalse();
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).DriverSettings.ContainsKey("capabilities").ShouldBeFalse();
        _h.Settings.GetSlot(1).Can.CanPark.ShouldBeFalse();
    }

    [Fact]
    public void Every_Can_is_on_to_start_with()
    {
        new SlotSettings { Slot = 1 }.Can.ShouldBe(new MountCapabilities());
    }

    [Fact]
    public void A_driver_can_be_limited_and_never_widened()
    {
        var driver = new MountCapabilities { CanPark = false, CanSlew = true };
        var chosen = new MountCapabilities { CanPark = true, CanSlew = false, CanSync = false };

        var effective = driver.Limited(chosen);

        (effective.CanPark, effective.CanSlew, effective.CanSync, effective.CanFindHome)
            .ShouldBe((false, false, false, true));
    }

    [Fact]
    public void The_pointing_options_hold_what_is_left()
    {
        var slot = SessionHarness.Simulated(1) with { Can = new MountCapabilities { CanPulseGuide = false } };

        var options = PointingOptionsFactory.From(slot, AlignmentMode.GermanPolar, new MountCapabilities());

        options.Capabilities.CanPulseGuide.ShouldBeFalse();
        options.Capabilities.CanPark.ShouldBeTrue();
    }

    [Fact]
    public void Setup_shows_every_Can_on_and_keeps_a_change()
    {
        var view = Setup();
        view.CanFlags.Count.ShouldBe(18);
        view.CanFlags.Values.ShouldAllBe(on => on);

        view.CanFlags[nameof(MountCapabilities.CanPark)] = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Can.CanPark.ShouldBeFalse();
        _h.Settings.GetSlot(1).Can.CanSlew.ShouldBeTrue();
        Setup().CanFlags[nameof(MountCapabilities.CanPark)].ShouldBeFalse();
    }

    [Fact]
    public void Reset_turns_them_all_on_again()
    {
        var view = Setup();
        view.CanFlags[nameof(MountCapabilities.CanPark)] = false;
        view.CanFlags[nameof(MountCapabilities.CanSync)] = false;

        view.ResetCan();

        view.CanFlags.Values.ShouldAllBe(on => on);
    }

    [Fact]
    public void A_connected_mount_tells_clients_and_pages_what_is_left()
    {
        _h.Configure(1, s => s with { Can = new MountCapabilities { CanPark = false } });
        _h.Slots[1].Connect(1);

        _h.Slots[1].Mount.Options.Capabilities.CanPark.ShouldBeFalse();
        new SlotDirectory(_h.Slots, _h.Settings).Panel(1).Read().Capabilities.ShouldNotBeNull().CanPark.ShouldBeFalse();
    }

    [Fact]
    public void The_simulator_keeps_its_mount_type_for_the_mount_card_and_no_Can_fields()
    {
        var fields = new SimulatorSettingsDescriptor().Fields;

        fields.Single(f => f.Key == "mountType").OnPage.ShouldBeTrue();
        fields.Any(f => f.Key.StartsWith("capabilities.", StringComparison.Ordinal)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_page_has_the_section_with_a_reset_and_the_mount_type_on_the_mount_card()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var sections = Regex.Matches(page, "<section[^>]*data-card=\"([a-z]+)\"[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var can = sections["can"];
        Regex.Matches(can, "type=\"checkbox\"").Count.ShouldBe(18);
        can.ShouldContain("name=\"canPark\"");
        Regex.IsMatch(can, "<button[^>]*>Reset</button>").ShouldBeTrue();
        sections["mount"].ShouldContain("name=\"mountType\"");
        page.ShouldNotContain("Simulator driver settings");
    }
}