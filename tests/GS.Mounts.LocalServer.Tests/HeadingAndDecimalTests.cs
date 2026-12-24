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
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.LocalServer.Web;
using LongitudeHint = GS.Mounts.WebUI.Pages.LongitudeHint;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The driver's name in its heading, and coordinates held in decimal degrees.</summary>
public sealed class HeadingAndDecimalTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public HeadingAndDecimalTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetupViewModel View() =>
        new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, _h.Sites);

    [Fact]
    public void Degrees_minutes_and_seconds_typed_in_a_box_become_decimal_degrees()
    {
        var view = View();
        view.Latitude = "33:54:00 S";
        view.Longitude = "151 12 00 E";

        view.TidyCoordinates();

        view.Latitude.ShouldBe("-33.9");
        view.Longitude.ShouldBe("151.2");
        view.LatitudeAlso.ShouldBe("33° 54′ 00.0″ S");
    }

    [Theory]
    [InlineData("51.50")]
    [InlineData("north")]
    [InlineData("")]
    public void Decimal_and_unreadable_text_is_left_as_typed(string typed)
    {
        var view = View();
        view.Latitude = typed;

        view.TidyCoordinates();

        view.Latitude.ShouldBe(typed);
    }

    // A longitude with its sign the wrong way round is asked about wherever one is typed, as in the wizard.
    [Theory]
    [InlineData("90", -6, "-90.0")]
    [InlineData("90 E", -6, "-90.0")]
    [InlineData("-90", -6, null)]
    [InlineData("", -6, null)]
    public async Task A_longitude_that_looks_reversed_is_asked_about(string typed, int offset, string? meant)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);

        var hint = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<LongitudeHint>(ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Longitude"] = typed, ["UtcOffset"] = TimeSpan.FromHours(offset)
            }))).ToHtmlString());

        if (meant is null) hint.Trim().ShouldBeEmpty();
        else hint.ShouldContain(meant);
    }

    [Theory]
    [InlineData("Sites.razor")]
    [InlineData("SlotSetup.razor")]
    public void The_pages_where_a_longitude_is_typed_ask(string page)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln"))) folder = folder.Parent;

        File.ReadAllText(Path.Combine(folder!.FullName, "src", "GS.Mounts.WebUI", "Pages", page))
            .ShouldContain("<LongitudeHint Longitude=\"@_view.Longitude\" />");
    }

    [Fact]
    public async Task The_sites_page_says_what_is_wrong_with_the_sites_file()
    {
        var folder = Path.GetDirectoryName(_h.SettingsFile)!;
        _h.Sites.Create(new("Garden", 51.5, -0.12, 40));
        var file = Path.Combine(folder, "sites.json");
        File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(
            File.ReadAllText(file), "(\"latitudeDeg\":\\s*)51\\.5", "${1}151.5"));

        var view = new SitesViewModel(new GS.Mounts.Infrastructure.Sites.SiteManager(folder, _h.Settings));

        view.Warning.ShouldNotBeNull().ShouldContain("cannot be used");
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            sites: new GS.Mounts.Infrastructure.Sites.SiteManager(folder, _h.Settings));
        using var client = new HttpClient { BaseAddress = host.Address };
        (await client.GetStringAsync("/sites")).ShouldContain("cannot be used");
    }

    [Fact]
    public void The_sites_form_does_the_same()
    {
        var view = new SitesViewModel(_h.Sites);
        view.Add();
        view.Latitude = "10:30:00 N";
        view.Longitude = "1:30 W";

        view.TidyCoordinates();

        view.Latitude.ShouldBe("10.5");
        view.Longitude.ShouldBe("-1.5");
    }

    private async Task<string> Page()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), sites: _h.Sites);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));
    }

    [Fact]
    public async Task The_boxes_ask_for_decimal_and_the_simulator_has_no_dialog_of_settings()
    {
        var page = await Page();

        page.ShouldNotContain("Simulator driver settings");
        page.ShouldContain("placeholder=\"51.5\"");
        page.ShouldContain("placeholder=\"-1.5\"");
        page.ShouldNotContain("placeholder=\"51:30:00 N\"");
    }

    [Fact]
    public async Task A_saved_sites_coordinates_show_in_decimal_and_in_degrees_minutes_and_seconds()
    {
        var id = _h.Sites.Create(new SiteInput("Garden", 48.25, 11, 500)).Id;
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(id) });

        var page = await Page();

        page.ShouldContain("value=\"48.25\"");
        page.ShouldContain("48° 15′ 00.0″ N");
    }
}
