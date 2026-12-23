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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The buttons of the Snap, Plots and Polar pages each have help beside them.</summary>
public sealed class CardButtonHelpTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new Web.SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private static int WithHelp(string page, string button) =>
        Regex.Matches(page, $"<button\\b[^>]*>\\s*{Regex.Escape(button)}\\s*</button>\\s*(<!--!-->\\s*)*<details class=\"help-tip\">").Count;

    [Fact]
    public async Task Each_snap_button_has_help()
    {
        _h.Slots[1].Connect(1);

        var page = await Page("/mount/1/snap");

        WithHelp(page, "Start").ShouldBe(2, page);
        WithHelp(page, "Pause").ShouldBe(2, page);
        WithHelp(page, "Reset to defaults").ShouldBe(1, page);
    }

    [Fact]
    public async Task Each_plot_button_has_help()
    {
        var page = await Page("/mount/1/charts");

        foreach (var button in new[] { "Start", "Pause", "Clear", "Fit", "Connect", "Reset to defaults" })
            WithHelp(page, button).ShouldBe(1, button + ": " + page);
        // The two zoom buttons share theirs.
        Regex.IsMatch(page, ">\\+</button>\\s*</span>\\s*(<!--!-->\\s*)*<details class=\"help-tip\">").ShouldBeTrue(page);
        // The two charts are chosen as one.
        Regex.IsMatch(page, "class=\"segmented\"[\\s\\S]*?</div>\\s*<details class=\"help-tip\">").ShouldBeTrue(page);
    }

    [Fact]
    public async Task Save_and_Cancel_have_help_on_both_polar_cards()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        services.AddSingleton<ISlotSetup>(new Web.SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        services.AddSingleton<IJSRuntime>(new NoScript());
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var panel = new SlotDirectory(_h.Slots, _h.Settings).Panel(1);

        // The tab is drawn once the page is live, so it is drawn here on its own.
        var tab = WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PolarTab>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Slot"] = 1, ["State"] = panel.Read(), ["Panel"] = panel
            }))).ToHtmlString()));

        WithHelp(tab, "Save").ShouldBe(2, tab);
        WithHelp(tab, "Cancel").ShouldBeGreaterThanOrEqualTo(2, tab);
    }

    private sealed class NoScript : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    [Fact]
    public async Task The_button_that_turns_RA_home_has_help()
    {
        _h.Configure(1, s => s with { Polar = s.Polar with { PoleClock = s.Polar.PoleClock with { RaHomeToleranceDegrees = 0 } } });
        var session = _h.Session();
        session.Connect(1);
        var panel = new SlotDirectory(_h.Slots, _h.Settings).Panel(1);
        // Turned away from home by the hand controller's way: the axis is moved a little, then stopped.
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 4));
        SessionHarness.Until(() => Math.Abs(panel.ReadPoleClock().RaOffsetFromHomeDegrees ?? 0) > 3, "the axis to turn");
        session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));

        var page = await Page("/mount/1?tab=polar");

        WithHelp(page, "Rotate RA to polar-scope home").ShouldBe(1, page);
    }

    [Fact]
    public async Task The_help_opens_below_the_row_of_buttons()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var style = await client.GetStringAsync("/_content/GS.Mounts.WebUI/app.css");

        style.ShouldContain(".button-help details.help-tip > p {");
        (await Page("/mount/1/charts")).ShouldContain("chart-bar button-help");
    }
}
