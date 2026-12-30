// Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later.
using System.Net;
using System.Text.RegularExpressions;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The buttons at the foot of a mount's setup page and of the server's settings page.</summary>
public sealed class FootButtonTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private async Task<string> Page(string path)
    {
        _h.Configure(1);
        var port = TestPort.Next();
        var files = new SettingsFiles(_h.Settings, ["Simulator"], slot => _h.Slots[slot].IsRunning, _h.Sites);
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers),
            server: new ServerSetup(_h.Settings, _h.Clock, port), files: files,
            import: new Infrastructure.Import.GsServerImport(
                _h.Settings, _h.Monitor, slot => _h.Slots[slot].IsRunning,
                Path.Combine(Path.GetTempPath(), "gsm-no-gsserver-" + port), [], readFile: files.ReadSlotOnto));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync(path));
    }

    private static string[] Foot(string page)
    {
        var bar = Regex.Match(page, "<div class=\"row actions sticky\">(.*?)</div>", RegexOptions.Singleline).Groups[1].Value;
        return [.. Regex.Matches(bar, "<(button|a|label)\\b[^>]*>(.*?)</\\1>", RegexOptions.Singleline)
            .Select(m => Regex.Replace(m.Groups[2].Value, "<[^>]*>|<!--.*?-->", "").Trim())];
    }

    [Fact]
    public async Task A_setup_page_has_all_its_buttons_in_the_row_at_the_foot()
    {
        var page = await Page("/mount/1/setup");

        Foot(page).ShouldBe(["Save settings", "Discard changes", "Reset card order", "Import settings", "Export settings"]);
        Regex.Matches(page, ">\\s*Import settings\\s*<").Count.ShouldBe(1);
        Regex.Matches(page, "href=\"export/mount/1\"").Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_settings_page_has_import_and_export_at_the_foot_and_no_section_for_them()
    {
        var page = await Page("/settings");

        Foot(page).ShouldBe(["Save settings", "Discard changes", "Import settings", "Export settings"]);
        page.ShouldNotContain("Settings file</h3>");
        page.ShouldNotContain("settings-file");
        Regex.IsMatch(page, "<a [^>]*href=\"export/server\"[^>]*download").ShouldBeTrue(page);
        Regex.IsMatch(page, "<input [^>]*type=\"file\"[^>]*>").ShouldBeTrue(page);
    }
}
