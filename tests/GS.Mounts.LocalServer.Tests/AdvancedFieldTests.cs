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
using System.Text.Json.Nodes;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A driver's seldom needed settings are folded away under "Advanced".</summary>
public sealed class AdvancedFieldTests : IDisposable
{
    private static readonly string[] Numbers =
        ["maximumRate", "acceleration", "latencyMilliseconds", "jitterMilliseconds"];

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    [Fact]
    public void The_simulators_numbers_are_its_advanced_settings()
    {
        var fields = new SlotSetupViewModel(Setup, 1).DriverFields;

        fields.Where(f => f.Advanced).Select(f => f.Key).ShouldBe(Numbers);
    }

    [Fact]
    public void The_advanced_settings_are_the_page_s_and_not_the_driver_dialog_s()
    {
        var view = new SlotSetupViewModel(Setup, 1);

        view.AdvancedFields.Select(f => f.Key).ShouldBe(Numbers);
        view.DialogFields.ShouldAllBe(f => !f.Advanced);
        view.DialogFields.ShouldNotBeEmpty();
    }

    [Fact]
    public void Resetting_the_advanced_section_leaves_the_driver_dialog_s_settings_alone()
    {
        _h.Configure(1, s => s with
        {
            PositionJumpAllowanceDegrees = 3,
            DriverSettings = new JsonObject { ["maximumRate"] = 9, ["capabilities"] = new JsonObject { ["canPark"] = false } }
        });
        var view = new SlotSetupViewModel(Setup, 1);

        view.ResetAdvanced();

        view.PositionJumpAllowance.ShouldBe("0.5");
        view.Fields["maximumRate"].ShouldBe(view.AdvancedFields.Single(f => f.Key == "maximumRate").Default ?? "");
        view.Fields["capabilities.canPark"].ShouldBe("False");
        _h.Settings.GetSlot(1).PositionJumpAllowanceDegrees.ShouldBe(3); // nothing is saved yet
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).PositionJumpAllowanceDegrees.ShouldBe(0.5);
    }

    [Fact]
    public async Task The_page_has_a_section_of_its_own_for_them_with_help_for_the_jump_allowance()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var section = Regex.Match(page, "<section id=\"advanced\"[^>]*>(.*?)</section>", RegexOptions.Singleline);
        section.Success.ShouldBeTrue();
        section.Value.ShouldContain("<h3>Advanced</h3>");
        var outside = page.Remove(section.Index, section.Length);
        foreach (var label in new[]
                 {
                     "Position jump allowance", "Fastest rate", "Acceleration", "Controller latency", "Latency jitter"
                 })
        {
            section.Value.ShouldContain(label);
            outside.ShouldNotContain(label);
        }
        page.ShouldNotContain("<details class=\"advanced\"");
        // The description waits behind a button beside the setting.
        var help = Regex.Match(section.Value, "<details class=\"help-tip\"([^>]*)>(.*?)</details>", RegexOptions.Singleline);
        help.Success.ShouldBeTrue();
        help.Groups[1].Value.ShouldNotContain("open");
        Regex.IsMatch(help.Value, "<summary[^>]*aria-label=\"Help[^\"]*\"[^>]*>\\?</summary>").ShouldBeTrue(help.Value);
        help.Value.ShouldContain("Position rejected");
        Regex.Count(section.Value, "Position rejected").ShouldBe(1);
        outside.ShouldContain("Mount type");
        outside.ShouldContain("Can park");
    }
}
