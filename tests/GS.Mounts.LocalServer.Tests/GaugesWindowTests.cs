// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The gauges in a window of their own.</summary>
public sealed class GaugesWindowTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path, bool connected = true)
    {
        _h.Configure(1);
        if (connected) _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private static string Card(string page) =>
        Regex.Match(page, "<section class=\"gauges-card\"[^>]*>(.*?)</section>", RegexOptions.Singleline).Groups[1].Value;

    // Just connected, there is no speed yet: the dial must not say what the axis is doing.
    [Fact]
    public async Task A_speed_dial_that_has_measured_nothing_names_no_state()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var state = new SlotDirectory(_h.Slots, _h.Settings).Panel(1).Read() with
        {
            Speed1 = new AxisReading(null, AxisMotion.Tracking), Speed2 = new AxisReading(0.004178, AxisMotion.Tracking)
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);

        var page = WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<MotionGauges>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["State"] = state
            }))).ToHtmlString()));

        string Dial(string name) => Regex.Match(page, $"<figure[^>]*data-gauge=\"{name}\".*?</figure>", RegexOptions.Singleline).Value;
        Dial("RaSpeed").ShouldNotContain("motion-tracking");
        Dial("RaSpeed").ShouldContain("<span class=\"motion\"></span>");
        Dial("DecSpeed").ShouldContain("motion-tracking");
        Dial("DecSpeed").ShouldContain("<span class=\"motion\">Tracking</span>");
    }

    [Fact]
    public async Task The_card_has_an_icon_at_the_top_that_opens_the_window()
    {
        var card = Card(await Page("/mount/1"));

        var link = Regex.Match(card, "<a class=\"breakout\"[^>]*>(.*?)</a>", RegexOptions.Singleline);
        link.Success.ShouldBeTrue(card);
        foreach (var attribute in new[]
                 {
                     "href=\"mount/1/gauges\"", "target=\"gs-mounts-gauges-1\"",
                     "title=\"Open the gauges in a window of their own\"", "window.open"
                 })
            link.Value.ShouldContain(attribute);
        link.Groups[1].Value.ShouldContain("<svg");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_window_holds_the_gauges_and_nothing_else(bool connected)
    {
        var page = await Page("/mount/1/gauges", connected);

        var card = Card(page);
        card.ShouldContain("<h3>Gauges</h3>");
        // GSServer's four, both axis speeds, the limit headroom and a connected German mount's flip angles.
        Regex.Matches(card, "data-gauge=").Count.ShouldBe(connected ? 8 : 7);
        card.ShouldNotContain("breakout");
        page.ShouldContain("GS Mount 1");
        page.ShouldNotContain("<nav");
        page.ShouldNotContain("<header");
        page.ShouldNotContain("card-actions");
        // The window's card is not one of those that can be dragged about.
        page.ShouldNotContain("data-cards=");
    }

    [Fact]
    public async Task A_mount_that_does_not_exist_says_so() =>
        (await Page("/mount/9/gauges")).ShouldContain("There is no such mount");
}
