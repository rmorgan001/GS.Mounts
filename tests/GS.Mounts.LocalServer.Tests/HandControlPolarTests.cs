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
using System.Text.Json.Nodes;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The pole-star clock on the phone's hand control page.</summary>
public sealed class HandControlPolarTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string mountType, string path = "/hc/1")
    {
        _h.Configure(1, s => s with { DriverSettings = new JsonObject { ["mountType"] = mountType } });
        _h.Slots[1].Connect(1);
        await using var host = await WebUiHost.StartAsync(
            TestPort.Next(), new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    [Theory]
    [InlineData("Polar")]
    [InlineData("GermanPolar")]
    public async Task An_equatorial_mount_has_a_polar_button_and_the_clock_starts_closed(string mountType)
    {
        var page = await Page(mountType);

        page.ShouldContain("class=\"hc-polar-open\"");
        page.ShouldContain("title=\"Show the pole-star clock full screen\"");
        page.ShouldNotContain("class=\"hc-polar\"");
        page.ShouldNotContain("hc-polar-on");
    }

    [Theory]
    [InlineData("GermanPolar")]
    [InlineData("AltAz")]
    public async Task Every_mount_has_a_view_menu_with_the_3d_model_and_it_starts_closed(string mountType)
    {
        var page = await Page(mountType);

        page.ShouldContain("class=\"hc-view\"");
        page.ShouldContain("class=\"hc-model-open\"");
        page.ShouldContain("title=\"Show the 3D model of the mount full screen\"");
        page.ShouldNotContain("class=\"hc-3d\"");
        page.ShouldNotContain("hc-polar-on");
        // The menu is a details element that is closed.
        System.Text.RegularExpressions.Regex.IsMatch(page, "<details class=\"hc-view\"(?![^>]*\\bopen\\b)").ShouldBeTrue();
    }

    [Fact]
    public async Task The_top_left_shows_only_the_mount_number_and_lists_the_mounts_to_choose()
    {
        var page = await Page("GermanPolar");

        System.Text.RegularExpressions.Regex.IsMatch(page, "<summary[^>]*>1</summary>").ShouldBeTrue();
        page.ShouldNotContain("<a class=\"hc-name\"");
        // Choosing it lists the mounts, each a link to its own hand control.
        page.ShouldContain("class=\"hc-name hc-mounts\"");
        page.ShouldContain("href=\"hc/1\"");
    }

    [Fact]
    public async Task The_phone_has_a_connect_button_and_lights_for_the_phone_and_the_mount_link()
    {
        var page = await Page("GermanPolar");

        // Not connected from this page (the harness connects another client): the button offers to connect and the
        // phone's light is off.
        page.ShouldContain("class=\"hc-connect\"");
        page.ShouldContain(">Connect<");
        // The lights are on the settings page, not on this one.
        page.ShouldNotContain("hc-dot");
        var settings = await Page("GermanPolar", "/hc/1/settings");
        settings.ShouldContain("class=\"hc-dot bad\"");
        settings.ShouldContain("<span class=\"hc-link-name\">Phone</span>");
        settings.ShouldContain("<span class=\"hc-link-name\">Mount link</span>");
        settings.ShouldNotContain("Mount</span>");
    }

    [Fact]
    public void The_3d_overlay_is_for_looking_only_and_keeps_stop_and_the_confirm_sheet()
    {
        var root = Root();
        var page = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "Pages", "HcMount.razor"));
        var overlay = page[page.IndexOf("<section class=\"hc-3d\"", StringComparison.Ordinal)..];
        overlay = overlay[..overlay.IndexOf("</section>", StringComparison.Ordinal)];
        overlay.ShouldContain("<Model3DCard");
        overlay.ShouldContain("ReadOnly=\"true\"");
        overlay.ShouldNotContain("Breakout");
        // The model has the whole height: no Close button, the View button leads back.
        overlay.ShouldNotContain("hc-3d-close");
        overlay.ShouldContain("<HcViewMenu");
        overlay.ShouldNotContain("hc-polar-bar");
        var css = File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "wwwroot", "handcontrol.css"));
        css.Split('\n').Single(l => l.StartsWith(".hc-page.hc-polar-on >", StringComparison.Ordinal))
            .ShouldContain(":not(.hc-3d)");
    }

    [Fact]
    public async Task An_altitude_azimuth_mount_has_the_polar_item_too()
    {
        var page = await Page("AltAz");

        page.ShouldContain("hc-pad");
        page.ShouldContain("class=\"hc-polar-open\"");
        System.Text.RegularExpressions.Regex.IsMatch(page, "class=\"hc-polar-open\"[^>]*\\bdisabled\\b").ShouldBeFalse();
    }

    // The overlay opens only once the page is live, so its markup is read from the page's source.
    [Fact]
    public void On_an_altitude_azimuth_mount_the_clock_says_it_is_for_equatorial_mounts()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcMount.razor"));
        var overlay = page[page.IndexOf("<section class=\"hc-polar\"", StringComparison.Ordinal)..];
        overlay = overlay[..overlay.IndexOf("</section>", StringComparison.Ordinal)];

        overlay.IndexOf("AlignmentMode.AltAz", StringComparison.Ordinal)
            .ShouldBeInRange(0, overlay.IndexOf("<PoleClockFront", StringComparison.Ordinal));
        overlay.ShouldContain("Text[\"PolarAltAzOnly\"]");
    }

    [Fact]
    public void The_overlay_hides_the_pad_but_keeps_stop_and_the_confirm_sheet()
    {
        var css = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", "handcontrol.css"));
        var rule = css.Split('\n').Single(l => l.StartsWith(".hc-page.hc-polar-on >", StringComparison.Ordinal));

        rule.ShouldContain(":not(.hc-polar)");
        rule.ShouldContain(":not(.hc-stop)");
        rule.ShouldContain(":not(.hc-sheet)");
        rule.ShouldContain("display:none");
        // The pad is a sibling of the others, and is not excluded.
        rule.ShouldNotContain("hc-pad");
    }

    [Fact]
    public void The_overlay_has_no_settings_of_its_own_and_uses_the_pages_colours()
    {
        var page = File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages", "HcMount.razor"));
        var overlay = page[page.IndexOf("<section class=\"hc-polar\"", StringComparison.Ordinal)..];
        overlay = overlay[..overlay.IndexOf("</section>", StringComparison.Ordinal)];

        overlay.ShouldContain("PoleClockFront");
        overlay.ShouldContain("AskRotate");
        overlay.ShouldNotContain("PoleClockBack");
        // As the 3D model: no Close button, the View button leads back.
        overlay.ShouldNotContain("ClosePolar");
        overlay.ShouldContain("<HcViewMenu");
        overlay.ShouldNotContain("FlipCard");
        File.ReadAllText(Path.Combine(Root(), "src", "GS.Mounts.WebUI", "wwwroot", "handcontrol.css"))
            .ShouldContain(".hc-polar .pole-reticle .star { fill:var(--bad)");
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GS.Mounts.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("The solution folder was not found");
    }
}
