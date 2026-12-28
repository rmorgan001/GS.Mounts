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
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The saved view on the back of the 3D card, as GS Point3D Web's Camera section.</summary>
public sealed class Model3DCameraTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Section()
    {
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));
        return Regex.Match(page, "<fieldset class=\"camera-view\".*?</fieldset>", RegexOptions.Singleline).Value;
    }

    private static string Button(string section, string words) => Regex.Match(
        section, $"<button [^>]*>\\s*{Regex.Escape(words)}\\s*</button>").Value;

    [Fact]
    public async Task With_no_saved_view_it_says_so_and_there_is_nothing_to_clear()
    {
        var section = await Section();

        section.ShouldContain("Camera");
        section.ShouldContain("No saved view; the default view is used.");
        section.ShouldNotContain("<dl");
        Button(section, "Save current view").ShouldNotBeEmpty();
        Button(section, "Reset to saved view").ShouldNotBeEmpty();
        Button(section, "Clear saved view").ShouldContain("disabled");
    }

    [Theory]
    [InlineData(0, 6, 0, "centred")]
    [InlineData(1.24, 6, -2, "1.2, 6, -2")]
    public async Task A_saved_view_shows_its_figures(double x, double y, double z, string pan)
    {
        _h.Settings.UpdateSlot(1, s => s with
        {
            Model3D = s.Model3D with { Camera = new Model3DCamera(152.46, 60, 38.5, x, y, z) }
        });

        var section = await Section();

        var figures = Regex.Matches(section, "<dt>([^<]*)</dt>\\s*<dd>([^<]*)</dd>")
            .Select(m => $"{m.Groups[1].Value}={m.Groups[2].Value}").ToArray();
        figures.ShouldBe(["Rotation=152.5°", "Tilt=60°", "Zoom=38.5", $"Pan={pan}"]);
        section.ShouldNotContain("No saved view");
        Button(section, "Clear saved view").ShouldNotBeEmpty();
        Button(section, "Clear saved view").ShouldNotContain("disabled");
    }
}
