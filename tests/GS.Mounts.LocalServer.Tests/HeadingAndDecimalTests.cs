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
using GS.Mounts.WebUI.ViewModels;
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
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), sites: _h.Sites);
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));
    }

    [Fact]
    public async Task The_driver_settings_heading_names_the_driver_and_the_boxes_ask_for_decimal()
    {
        var page = await Page();

        page.ShouldContain("Simulator driver settings");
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
