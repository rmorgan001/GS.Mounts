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
    public async Task The_page_folds_them_away_until_asked_for()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var folds = Regex.Matches(page, "<details class=\"advanced\"([^>]*)>(.*?)</details>", RegexOptions.Singleline);
        // The mount's own seldom needed setting has a fold of its own, with what it is for.
        var own = folds.Single(f => f.Value.Contains("Position jump allowance"));
        own.Groups[1].Value.ShouldNotContain("open");
        own.Value.ShouldContain("Position rejected");
        var folded = folds.Single(f => f.Value.Contains("Fastest rate"));
        folded.Groups[1].Value.ShouldNotContain("open");
        folded.Groups[2].Value.ShouldContain("<summary>Advanced</summary>");
        var outside = page.Remove(folded.Index, folded.Length);
        foreach (var label in new[]
                 {
                     "Fastest rate", "Acceleration", "Controller latency", "Latency jitter"
                 })
        {
            folded.Groups[2].Value.ShouldContain(label);
            outside.ShouldNotContain(label);
        }
        outside.ShouldContain("Mount type");
        outside.ShouldContain("Can park");
    }
}
