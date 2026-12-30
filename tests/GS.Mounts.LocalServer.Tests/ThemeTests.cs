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
using System.Globalization;
using System.Text.RegularExpressions;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The look shared with the other Green Swamp pages: a colour switch at the top and its themes.</summary>
public sealed class ThemeTests : IAsyncLifetime
{
    private readonly SessionHarness _h = new();
    private WebUiHost _host = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var port = TestPort.Next();
        _host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        _client = new HttpClient { BaseAddress = _host.Address };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _host.DisposeAsync();
        _h.Dispose();
    }

    private async Task<string> Header() => Regex.Match(
        WebUtility.HtmlDecode(await _client.GetStringAsync("/")), "<header.*?</header>", RegexOptions.Singleline).Value;

    private Task<string> Asset(string name) => _client.GetStringAsync("/_content/GS.Mounts.WebUI/" + name);

    [Fact]
    public async Task The_header_offers_the_five_colour_themes()
    {
        var header = await Header();

        var buttons = Regex.Matches(header, "<button[^>]*data-theme=\"(\\w+)\"[^>]*>(.*?)</button>",
            RegexOptions.Singleline);

        buttons.Select(b => (b.Groups[1].Value, b.Groups[2].Value.Trim())).ShouldBe(
        [
            ("day", "Day"), ("dark", "Dark"), ("dusk", "Dusk"), ("night", "Night"), ("custom", "Custom")
        ]);
        header.ShouldContain("class=\"theme-switch\"");
        header.ShouldContain("STOP ALL");
    }

    [Fact]
    public async Task The_users_own_colours_can_be_changed()
    {
        var page = WebUtility.HtmlDecode(await _client.GetStringAsync("/"));

        page.ShouldContain("Your own colours");
        Regex.Matches(page, "<input type=\"color\" data-colour=\"(\\w+)\"").Select(m => m.Groups[1].Value)
            .ShouldBe(["bg", "text", "accent", "warn", "fail"]);
    }

    [Fact]
    public async Task Every_theme_has_its_colours_and_dark_is_the_default()
    {
        var script = await Asset("theme.js");
        var style = await Asset("app.css");

        script.ShouldContain("window.gsmTheme");
        script.ShouldContain("|| 'dark'");
        foreach (var theme in new[] { "day", "dusk", "night", "custom" })
            style.ShouldContain($":root[data-theme=\"{theme}\"]");
    }

    // Red light leaves night vision alone; any green or blue would not.
    [Fact]
    public async Task The_night_theme_is_red_only()
    {
        var style = await Asset("app.css");
        var night = Regex.Match(style, ":root\\[data-theme=\"night\"\\]\\s*\\{(.*?)\\}", RegexOptions.Singleline)
            .Groups[1].Value;

        // All it sets, but for the one that is no colour and only makes the browser draw its own controls dark.
        var set = Regex.Replace(night, @"/\*.*?\*/", "", RegexOptions.Singleline)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(d => d != "color-scheme: dark").ToList();

        set.Count.ShouldBeGreaterThan(10);
        // Each a hex colour with no green or blue in it, however it is written: a name or an rgb() would be refused.
        set.Where(d => !Regex.IsMatch(d, @"^--[\w-]+:\s*#([0-9a-f]00|[0-9a-f]{2}0000)$", RegexOptions.IgnoreCase))
            .ShouldBeEmpty();
    }

    // app.css paints the page in the theme's colour. A later sheet that paints html or body on every page takes that
    // away, as the hand control's did: in Day the help was dark text on a black page.
    [Fact]
    public async Task Only_the_themes_stylesheet_paints_every_page()
    {
        var sheets = Regex.Matches(await _client.GetStringAsync("/"), "_content/GS\\.Mounts\\.WebUI/([^\"]+\\.css)")
            .Select(m => m.Groups[1].Value).Where(name => name != "app.css").ToList();
        sheets.ShouldContain("handcontrol.css");

        foreach (var sheet in sheets)
        {
            var css = Regex.Replace(await Asset(sheet), @"/\*.*?\*/", "", RegexOptions.Singleline);
            Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")
                .Where(rule => rule.Groups[1].Value.Split(',').Any(one => one.Trim() is "html" or "body" or ":root")
                    && Regex.IsMatch(rule.Groups[2].Value, @"(^|;)\s*background(-color)?\s*:"))
                .Select(rule => rule.Value.Trim())
                .ShouldBeEmpty(sheet);
        }
    }

    // The wizard's guide card and the offer of a tour are put on the page beside everything else, so only their layer
    // keeps them out of the way of a question: above the header, below what a question dims the page with.
    [Fact]
    public async Task A_question_is_in_front_of_the_tour_s_small_cards()
    {
        async Task<int> Layer(string sheet, string rule) => int.Parse(
            Regex.Match(await Asset(sheet), @"(?m)^" + Regex.Escape(rule) + @"\s*\{[^}]*z-index:\s*(\d+)").Groups[1].Value,
            CultureInfo.InvariantCulture);
        var question = await Layer("app.css", ".confirm-backdrop");
        var header = await Layer("app.css", "header");

        foreach (var card in new[] { ".tour-coach", ".tour-offer" })
            (await Layer("tour.css", card)).ShouldBeInRange(header + 1, question - 1, card);
    }

    [Fact]
    public async Task The_fonts_come_from_the_server_itself()
    {
        var page = await _client.GetStringAsync("/");
        var fonts = await Asset("fonts/fonts.css");

        page.ShouldContain("fonts/fonts.css");
        // Nothing is fetched from elsewhere; a licence note may well name an address.
        foreach (var style in new[] { fonts, await Asset("app.css") })
            Regex.IsMatch(style, @"url\(\s*[""']?(https?:)?//|@import").ShouldBeFalse();
        var file = Regex.Match(fonts, "url\\(\"([^\"]+\\.woff2)\"\\)").Groups[1].Value;
        (await _client.GetByteArrayAsync("/_content/GS.Mounts.WebUI/fonts/" + file)).Length.ShouldBeGreaterThan(1000);
        (await Asset("fonts/OFL.txt")).ShouldContain("Open Font License", Case.Insensitive);
    }
}
