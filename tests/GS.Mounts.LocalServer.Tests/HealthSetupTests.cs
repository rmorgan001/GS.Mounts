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
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A slot's health thresholds in its setup (docs/specs/mount-health.md).</summary>
public sealed class HealthSetupTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel View() => new(Setup, 1);

    private static HealthRow Row(SlotSetupViewModel view, string name) => view.HealthRows.Single(r => r.Name == name);

    [Fact]
    public void The_defaults_are_shown_with_no_red_for_limits_and_none_set_for_freshness()
    {
        var view = View();

        view.HealthRows.Select(r => r.Name).ShouldBe(
            ["freshness", "pollRate", "roundTrip", "linkErrors", "pulseLatency", "pulseAccuracy", "limits"]);
        (Row(view, "pollRate").Amber, Row(view, "pollRate").Red).ShouldBe(("80", "50"));
        (Row(view, "freshness").Amber, Row(view, "freshness").Red).ShouldBe(("2", ""));
        (Row(view, "limits").Amber, Row(view, "limits").HasRed).ShouldBe(("5", false));
    }

    [Fact]
    public void A_change_is_saved()
    {
        var view = View();
        Row(view, "linkErrors").Red = "9";
        Row(view, "freshness").Red = "4";
        Row(view, "limits").Amber = "7.5";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Health.ShouldBe(
            new HealthSettings { LinkErrorsRed = 9, FreshnessRedSeconds = 4, LimitAmberDegrees = 7.5 });
        Row(View(), "linkErrors").Red.ShouldBe("9");
    }

    [Fact]
    public void Red_no_worse_than_amber_is_refused_with_the_reason()
    {
        var view = View();
        Row(view, "pollRate").Red = "90";

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("poll rate");
        _h.Settings.GetSlot(1).Health.ShouldBe(new HealthSettings());
    }

    [Fact]
    public void Reset_puts_the_defaults_back()
    {
        _h.Configure(1, s => s with { Health = new HealthSettings { LinkErrorsRed = 9, FreshnessRedSeconds = 4 } });
        var view = View();

        view.ResetHealth();
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Health.ShouldBe(new HealthSettings());
    }

    [Fact]
    public async Task The_section_is_on_the_setup_page()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), setup: Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        page.ShouldContain("id=\"health\"");
        page.ShouldContain("Health thresholds");
        page.ShouldContain("Reset to defaults");
        page.ShouldContain("Pulse accuracy");
    }
}
