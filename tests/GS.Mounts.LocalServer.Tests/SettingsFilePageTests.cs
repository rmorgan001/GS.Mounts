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
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Export and import on the setup pages and the settings page.</summary>
public sealed class SettingsFilePageTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SettingsFiles Files =>
        new(_h.Settings, ["Simulator"], slot => _h.Slots[slot].IsRunning, _h.Sites);

    private async Task<(WebUiHost Host, HttpClient Client)> Serving()
    {
        var port = TestPort.Next();
        var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers),
            server: new ServerSetup(_h.Settings, _h.Clock, port), files: Files,
            import: new Infrastructure.Import.GsServerImport(
                _h.Settings, _h.Monitor, slot => _h.Slots[slot].IsRunning,
                Path.Combine(Path.GetTempPath(), "gsm-no-gsserver-" + port), [], readFile: Files.ReadSlot));
        return (host, new HttpClient { BaseAddress = host.Address });
    }

    [Theory]
    [InlineData("/export/mount/1", "gs-mount-1-settings.json", "GreenSwampMounts.Mount")]
    [InlineData("/export/server", "gs-mounts-server-settings.json", "GreenSwampMounts.Server")]
    public async Task Export_downloads_a_named_JSON_file(string path, string name, string type)
    {
        var (host, client) = await Serving();
        await using var _ = host;
        using var __ = client;

        var response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        response.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
        response.Content.Headers.ContentDisposition.FileName!.Trim('"').ShouldBe(name);
        (await response.Content.ReadAsStringAsync()).ShouldContain(type);
    }

    [Theory]
    [InlineData("/export/mount/0")]
    [InlineData("/export/mount/7")]
    public async Task There_is_no_file_for_a_slot_there_is_not(string path)
    {
        var (host, client) = await Serving();
        await using var _ = host;
        using var __ = client;

        (await client.GetAsync(path)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/settings", "export/server", false)]
    public async Task The_page_offers_export_and_import(string path, string export, bool connected)
    {
        if (connected) _h.Slots[1].Connect(1);
        var (host, client) = await Serving();
        await using var _ = host;
        using var __ = client;

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(path));

        Regex.IsMatch(page, $"<a [^>]*href=\"{export}\"[^>]*download").ShouldBeTrue("no export link");
        var input = Regex.Matches(page, "<input [^>]*>").Select(m => m.Value)
            .SingleOrDefault(i => i.Contains("type=\"file\"") && i.Contains("accept=\".json\""));
        input.ShouldNotBeNull(string.Join(' ', Regex.Matches(page, "<input [^>]*file[^>]*>").Select(m => m.Value)));
        input.Contains("disabled").ShouldBe(connected);
        page.Contains("Disconnect GS Mount 1 to import").ShouldBe(connected);
        page.ShouldNotContain("Replace the settings");
    }

    [Fact]
    public async Task The_setup_page_has_one_import_button_and_an_export_beside_it()
    {
        var (host, client) = await Serving();
        await using var _ = host;
        using var __ = client;

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        Regex.Matches(page, @"<button[^>]*>\s*Import settings\s*</button>").Count.ShouldBe(1);
        Regex.IsMatch(page, "<a [^>]*href=\"export/mount/1\"[^>]*download").ShouldBeTrue("no export link");
        page.ShouldNotContain("settings-file");
        page.ShouldNotContain("Replace the settings");
        page.ShouldNotContain("Import from GSServer"); // that is one of the choices once the button is pressed
    }

    [Theory]
    [InlineData("/settings", "Settings file")]
    public async Task The_section_is_named_for_what_it_holds(string path, string title)
    {
        var (host, client) = await Serving();
        await using var _ = host;
        using var __ = client;

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(path));

        Regex.Match(page, "<section class=\"settings-file\"[^>]*>\\s*<h3[^>]*>([^<]*)</h3>").Groups[1].Value
            .ShouldBe(title);
    }

    // ---- Import asks first -----------------------------------------------------------------------------

    private string MountFile(string name)
    {
        _h.Configure(1, s => s with { DisplayName = name });
        var file = Files.ExportSlot(1);
        _h.Configure(1, s => s with { DisplayName = "Before" });
        return file;
    }

    [Fact]
    public void A_chosen_file_replaces_nothing_until_confirmed()
    {
        var file = MountFile("From the file");
        var view = new SettingsFileViewModel(Files, 1);

        view.Choose("mine.json", file);
        view.Waiting.ShouldBe("mine.json");
        _h.Settings.GetSlot(1).DisplayName.ShouldBe("Before");

        view.Confirm().ShouldBeTrue(view.ErrorMessage);

        view.Waiting.ShouldBeNull();
        view.Imported.ShouldBeTrue();
        _h.Settings.GetSlot(1).DisplayName.ShouldBe("From the file");
        view.Confirm().ShouldBeFalse(); // a second press
    }

    [Fact]
    public void Cancelling_forgets_the_file()
    {
        var file = MountFile("From the file");
        var view = new SettingsFileViewModel(Files, 1);
        view.Choose("mine.json", file);

        view.Cancel();

        view.Confirm().ShouldBeFalse();
        _h.Settings.GetSlot(1).DisplayName.ShouldBe("Before");
    }

    [Fact]
    public void A_file_that_cannot_be_used_says_why()
    {
        var view = new SettingsFileViewModel(Files, null);
        view.Choose("odd.json", "not json");

        view.Confirm().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("cannot be read");
        view.Imported.ShouldBeFalse();
    }
}
