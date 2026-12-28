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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A link from a site's coordinates to Google Maps, on the Sites page.</summary>
public sealed class SiteMapLinkTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    [Fact]
    public void A_saved_site_links_to_its_place_with_a_point_for_the_decimal_whatever_the_culture()
    {
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        _h.Sites.Create(new SiteInput("Roof", 51.5, -1.25, 100));

        new SitesViewModel(_h.Sites).Rows.Single(r => r.Name == "Roof").MapUrl
            .ShouldBe("https://www.google.com/maps?q=51.5,-1.25");
    }

    [Fact]
    public void The_form_links_once_both_coordinates_can_be_read()
    {
        var view = new SitesViewModel(_h.Sites);
        view.Add();
        view.MapUrl.ShouldBeNull();

        view.Latitude = "10:30:00 N";
        view.MapUrl.ShouldBeNull();
        view.Longitude = "1:30 W";

        view.MapUrl.ShouldBe("https://www.google.com/maps?q=10.5,-1.5");

        view.Latitude = "north";
        view.MapUrl.ShouldBeNull();
    }

    [Fact]
    public async Task The_page_has_the_link_opening_a_new_tab_without_giving_the_opener()
    {
        _h.Sites.Create(new SiteInput("Roof", 51.5, -1.25, 100));
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor,
            new CircuitTracker(_h.Clock), sites: _h.Sites);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/sites"));

        // The link to the site's place itself: the menu has links of its own with these attributes.
        var link = Regex.Matches(page, "<a [^>]*>").Select(m => m.Value)
            .Single(a => a.Contains("href=\"https://www.google.com/maps?q=51.5,-1.25\""));
        link.ShouldContain("target=\"_blank\"");
        link.ShouldContain("rel=\"noopener noreferrer\"");
    }
}
