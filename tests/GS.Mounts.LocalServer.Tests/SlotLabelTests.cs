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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A slot is named everywhere as the ASCOM Chooser names it (spec section 13.1).</summary>
public sealed class SlotLabelTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void The_Chooser_the_registry_and_the_pages_use_the_same_names()
    {
        foreach (var served in ComClasses.All.Where(c => c.IsTelescope))
        {
            served.ProgId.ShouldBe(SlotLabel.ProgId(served.Slot));
            ((System.Runtime.InteropServices.ProgIdAttribute)served.Type.GetCustomAttributes(
                typeof(System.Runtime.InteropServices.ProgIdAttribute), false).Single()).Value.ShouldBe(served.ProgId);
            ComRegistration.Description(served.Slot).ShouldBe(SlotLabel.ChooserName(served.Slot));
        }
        SlotLabel.ChooserName(3).ShouldBe("GS Mount 3");
        SlotLabel.ProgId(3).ShouldBe("ASCOM.GS.Mount3.Telescope");
    }

    [Theory]
    [InlineData("EQ6-R", "Sky-Watcher", "COM5", "EQ6-R · Sky-Watcher · COM5")]
    [InlineData("EQ6-R", "Simulator", null, "EQ6-R · Simulator")]
    [InlineData("", "Simulator", null, "Simulator")]
    [InlineData("Mount 2", "Simulator", null, "Simulator")] // the name earlier builds gave a mount with none
    [InlineData("GS Mount 2", "Simulator", null, "Simulator")]
    [InlineData("EQ6-R", null, null, "(not configured)")]
    public void The_third_line_says_what_the_slot_is(string name, string? driver, string? port, string line) =>
        SlotLabel.Details(2, name, driver, port, "(not configured)").ShouldBe(line);

    [Theory]
    [InlineData("EQ6-R", "GS Mount 2: EQ6-R")]
    [InlineData("", "GS Mount 2")]
    [InlineData(null, "GS Mount 2")]
    public void A_mounts_title_has_its_own_name_if_it_has_one(string? name, string title) =>
        SlotLabel.Titled("GS Mount 2", 2, name).ShouldBe(title);

    private async Task<string> Page(string path, LogSource? logs = null)
    {
        _h.Configure(1, s => s with { DisplayName = "EQ6-R" });
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), logs: logs);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private static string Between(string page, string tag) =>
        Regex.Match(page, $"<{tag}[^>]*>(.*?)</{tag}>", RegexOptions.Singleline).Groups[1].Value;

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/setup")]
    public async Task A_mount_s_pages_are_headed_by_its_name_and_details(string path)
    {
        var page = await Page(path);

        var head = Between(page, "h1");
        head.ShouldContain("GS Mount 1");
        head.ShouldNotContain("ASCOM.GS.Mount1.Telescope");
        head.ShouldContain("EQ6-R · Simulator");
        Regex.IsMatch(page, @"(?<!GS )\b(Mount|Slot) 1\b").ShouldBeFalse(path);
    }

    // A window broken out is small, and its mount already known: the name alone (owner).
    [Theory]
    [InlineData("/mount/1/hand")]
    [InlineData("/mount/1/actions")]
    [InlineData("/mount/1/coordinates")]
    [InlineData("/mount/1/model")]
    public async Task A_window_broken_out_is_headed_by_the_mount_s_name_alone(string path)
    {
        var page = await Page(path);

        System.Net.WebUtility.HtmlDecode(Regex.Replace(Between(page, "h2"), "<[^>]*>|<!--.*?-->", "")).Trim()
            .ShouldBe("GS Mount 1");
    }

    [Theory]
    [InlineData("/mount/1")]
    [InlineData("/mount/1/setup")]
    public async Task A_mount_s_pages_are_titled_by_its_Chooser_name(string path) =>
        // The page's own title follows the one the site starts with.
        Regex.Matches(await Page(path), "<title>(.*?)</title>")[^1].Groups[1].Value.ShouldContain("GS Mount 1");

    [Fact]
    public async Task The_menu_and_the_overview_show_every_slot_s_lines()
    {
        var page = await Page("/");

        foreach (var part in new[] { Between(page, "nav"), Between(page, "main") })
        {
            part.ShouldContain("GS Mount 1");
            part.ShouldContain("ASCOM.GS.Mount6.Telescope");
            part.ShouldContain("EQ6-R · Simulator");
        }
        Between(page, "nav").ShouldContain("(not configured)");
        // The overview says it with the slot's health, and a dash for its driver.
        Between(page, "main").ShouldContain("Not configured");
    }

    [Fact]
    public async Task The_logs_filter_names_the_slots()
    {
        // The page has its filters only where there are logs.
        var folder = Directory.CreateTempSubdirectory("gsm-mon-").FullName;
        try
        {
            using var monitor = new Infrastructure.Logging.MountMonitor(folder, _h.Clock, new MonitorSettings());

            var page = await Page("/logs", new LogSource(monitor, folder));

            var filter = Regex.Match(page, "data-filter=\"slot\".*?</details>", RegexOptions.Singleline).Value;
            Regex.Matches(filter, "<input type=\"checkbox\"[^>]*>([^<]*)</label>").Select(m => m.Groups[1].Value.Trim())
                .ShouldBe(["Server", .. Enumerable.Range(1, SlotSettings.SlotCount).Select(n => $"GS Mount {n}")]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_tray_and_the_messages_use_the_Chooser_name()
    {
        TrayText.Setup(4).ShouldBe("GS Mount 4 setup…");
        _h.Configure(1);
        _h.Slots[1].Connect(1);

        Should.Throw<SettingsException>(() => _h.Settings.UpdateSlot(1, s => s with { DriverId = null }))
            .Message.ShouldStartWith("Disconnect GS Mount 1 to change");
    }
}
