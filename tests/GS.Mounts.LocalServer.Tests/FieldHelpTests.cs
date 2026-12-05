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
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Every field in the cards of a mount's setup page has a button that says what it is for.</summary>
public sealed class FieldHelpTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Cards()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));
        var cards = Regex.Match(page, "<div class=\"cards settings\"[^>]*>(.*?)<div class=\"confirm-backdrop",
            RegexOptions.Singleline).Groups[1].Value;
        return Regex.Replace(cards, "<!--.*?-->", "", RegexOptions.Singleline);
    }

    // What is left once each field with a button, and each table row with one, is taken away.
    private static string Without(string html)
    {
        html = Regex.Replace(html, "<tr[^>]*>(?:(?!</tr>).)*help-tip(?:(?!</tr>).)*</tr>", "", RegexOptions.Singleline);
        for (var start = html.IndexOf("<div class=\"setting-help\"", StringComparison.Ordinal);
             start >= 0;
             start = html.IndexOf("<div class=\"setting-help\"", StringComparison.Ordinal))
        {
            var depth = 0;
            foreach (Match tag in Regex.Matches(html[start..], "<div\\b|</div>"))
            {
                depth += tag.Value == "</div>" ? -1 : 1;
                if (depth != 0) continue;
                html = html.Remove(start, tag.Index + tag.Length);
                break;
            }
        }
        return html;
    }

    [Fact]
    public async Task No_field_is_without_its_button()
    {
        var cards = await Cards();

        cards.ShouldNotBeEmpty();
        Regex.Matches(Without(cards), "<(input|select)\\b[^>]*>").Select(m => m.Value).ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_button_names_its_field_and_says_something()
    {
        var cards = await Cards();

        var tips = Regex.Matches(cards, "<details class=\"help-tip\"[^>]*>\\s*<summary[^>]*aria-label=\"Help: ([^\"]*)\"[^>]*>\\?</summary>\\s*<p[^>]*>(.*?)</p>", RegexOptions.Singleline);
        tips.Count.ShouldBeGreaterThan(40);
        foreach (Match tip in tips)
        {
            tip.Groups[1].Value.Trim().ShouldNotBeEmpty();
            // A missing description would show its own name.
            tip.Groups[2].Value.Trim().ShouldNotStartWith("Tip", Case.Sensitive, tip.Groups[1].Value);
            tip.Groups[2].Value.Trim().Length.ShouldBeGreaterThan(30, tip.Groups[1].Value);
        }
        var named = tips.Select(t => t.Groups[1].Value).ToList();
        foreach (var field in new[] { "Name", "Driver", "Control", "Position jump allowance (°)", "Fastest rate (°/s)", "Latitude (°, north positive)", "Lowest altitude (°)", "Sidereal", "Data freshness" })
            named.ShouldContain(field);
    }

    [Fact]
    public void Every_driver_s_advanced_setting_has_a_description_in_each_language()
    {
        var keys = Server.Drivers().SelectMany(d => d.Settings.Fields).Where(f => f.Advanced)
            .Select(f => "Tip" + f.LabelResourceKey).ToList();
        keys.ShouldNotBeEmpty();
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "GS.Mounts.sln"))) folder = Path.GetDirectoryName(folder)!;
        foreach (var language in new[] { "", ".de-DE", ".fr-FR", ".it-IT", ".zh-CN" })
        {
            var words = File.ReadAllText(Path.Combine(folder, "src", "GS.Mounts.Localization", $"Strings{language}.resx"));
            foreach (var key in keys) words.ShouldContain($"name=\"{key}\"", Case.Sensitive, language);
        }
    }
}
