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
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The rates card, text size buttons, and the Actions card's own window.</summary>
public sealed class LayoutRequestTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Fact]
    public async Task Guide_and_tracking_rates_share_the_rates_card_with_the_rate_buttons()
    {
        var page = await Page("/mount/1/setup");

        var cards = Regex.Matches(page, "<section[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).ToList();
        var rates = cards.Single(c => c.Contains("<h3>Rates</h3>"));
        Regex.Matches(rates, "<h3>").Count.ShouldBe(1);
        rates.ShouldContain("<h4>Guide rates</h4>");
        rates.ShouldContain("<h4>Tracking rates (″/s)</h4>");
        // The move and pulse rates are cards of their own, each with a reset.
        foreach (var words in new[] { "Move rates", "Pulse rates" })
        {
            Regex.IsMatch(rates, $"<button[^>]*>{words}[^<]*</button>").ShouldBeFalse(words);
            var card = cards.Single(c => c.Contains($"<h3>{words}"));
            Regex.IsMatch(card, "<button[^>]*>Reset</button>").ShouldBeTrue(words);
        }
        rates.ShouldNotContain("Sync limit");
        rates.ShouldNotContain("driver settings");
        cards.Single(c => c.Contains("Limits</h3>")).ShouldNotContain("Guide rates");
    }

    [Fact]
    public async Task A_driver_with_nothing_left_for_a_dialog_has_no_driver_settings_button()
    {
        var page = await Page("/mount/1/setup");

        Regex.Count(page, "<button[^>]*>Simulator driver settings</button>").ShouldBe(0);
        page.ShouldContain("<section id=\"advanced\"");
    }

    [Fact]
    public async Task The_header_has_text_size_buttons_after_On_top()
    {
        var page = await Page("/");

        var header = Regex.Match(page, "<header[^>]*>(.*?)</header>", RegexOptions.Singleline).Groups[1].Value;
        header.ShouldContain("gsmText.step(-1)");
        header.ShouldContain("gsmText.step(1)");
        header.ShouldContain("Smaller text");
        header.ShouldContain("Larger text");
        header.IndexOf("text-size", StringComparison.Ordinal)
            .ShouldBeLessThan(header.IndexOf("theme-switch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_Actions_card_offers_a_window_of_its_own()
    {
        var page = await Page("/mount/1");

        var card = Regex.Match(page, "<section class=\"card-actions\"[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .Groups[1].Value;
        card.ShouldContain("class=\"breakout\"");
        card.ShouldContain("href=\"mount/1/actions\"");
    }

    [Fact]
    public async Task The_coordinates_bar_offers_a_window_of_its_own()
    {
        var page = await Page("/mount/1");

        var bar = Regex.Match(page, "<aside class=\"coord-panel[^>]*>(.*?)</aside>", RegexOptions.Singleline)
            .Groups[1].Value;
        bar.ShouldContain("href=\"mount/1/coordinates\"");
    }

    [Fact]
    public async Task The_window_holds_the_coordinates_bar_under_the_mount_s_name()
    {
        var page = await Page("/mount/1/coordinates");

        page.ShouldNotContain("<nav");
        page.ShouldNotContain("<header");
        page.ShouldContain("GS Mount 1");
        var bar = Regex.Match(page, "<aside class=\"coord-panel[^>]*>(.*?)</aside>", RegexOptions.Singleline)
            .Groups[1].Value;
        // Each reading by its own label, and the state by its words: "RA" alone is also part of "Tracking".
        foreach (var label in new[] { "Ra", "Dec", "Lst" }) bar.ShouldContain($"<dt>{label}</dt>", Case.Sensitive);
        bar.ShouldContain(">Tracking</span>", Case.Sensitive);
        bar.ShouldNotContain("mount/1/coordinates");
    }

    // Name, ProgId and details on one line, above the coordinates.
    [Theory]
    [InlineData("/mount/1")]
    public async Task The_slot_s_label_is_one_line_above_the_coordinates_bar(string path)
    {
        var page = await Page(path);

        var heading = Regex.Match(page, "<h1[^>]*>(.*?)</h1>", RegexOptions.Singleline);
        heading.Groups[1].Value.ShouldContain("class=\"slot-label line\"");
        heading.Index.ShouldBeLessThan(page.IndexOf("<aside class=\"coord-panel", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_window_holds_the_Actions_card_and_nothing_to_break_out_again()
    {
        var page = await Page("/mount/1/actions");

        page.ShouldNotContain("<nav");
        page.ShouldNotContain("<header");
        var card = Regex.Match(page, "<section class=\"card-actions\"[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .Groups[1].Value;
        foreach (var words in new[] { "Stop", "GoTo", "Spiral search", "Park", "Unpark", "Find home" })
            card.ShouldContain(words);
        card.ShouldNotContain("class=\"breakout\"");
    }
}
