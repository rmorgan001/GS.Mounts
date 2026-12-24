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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The site is chosen on the back of the pole-star clock.</summary>
public sealed class PoleClockSiteTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly Site _garden, _hilltop;

    public PoleClockSiteTests()
    {
        _garden = _h.Sites.Create(new("Garden", 51.5, -0.1, 30));
        _hilltop = _h.Sites.Create(new("Hilltop", 52, -1.5, 100));
    }

    public void Dispose() => _h.Dispose();

    private PolarTabViewModel View() => new(new Web.SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    private string SiteName() => new SlotDirectory(_h.Slots, _h.Settings, sites: _h.Sites).Panel(1).ReadPoleClock().SiteName;

    private Task<string> Back(SlotSite? site, bool locked = false) => Drawn<PoleClockBack>(new()
    {
        ["Draft"] = new PoleClockSettings(), ["Changed"] = (Action<PoleClockSettings>)(_ => { }),
        ["Sites"] = _h.Sites.GetAll(), ["Site"] = site, ["SiteLocked"] = locked
    });

    private static string Dropdown(string page)
    {
        var from = page.IndexOf("<select name=\"poleSite\"", StringComparison.Ordinal);
        from.ShouldBeGreaterThan(0, page);
        return page[from..page.IndexOf("</select>", from, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task The_back_offers_every_saved_site_and_no_link_to_the_sites_page()
    {
        var page = await Back(SlotSite.LinkedTo(_hilltop.Id));

        var dropdown = Dropdown(page);
        dropdown.ShouldContain($"value=\"{_garden.Id}\"");
        dropdown.ShouldContain("Garden");
        dropdown.ShouldContain($"value=\"{_hilltop.Id}\" selected");
        page.ShouldNotContain("href=\"sites\"");
    }

    [Fact]
    public async Task A_mount_with_a_site_of_its_own_has_that_as_a_choice_too()
    {
        var dropdown = Dropdown(await Back(SlotSite.Of(new CustomSite { Name = "Camp", LatitudeDeg = 50, LongitudeDeg = 1 })));

        dropdown.ShouldContain("<option value selected>");
        dropdown.ShouldContain("Camp");
    }

    [Fact]
    public async Task The_site_cannot_be_changed_while_a_drift_alignment_runs()
    {
        Dropdown(await Back(SlotSite.LinkedTo(_garden.Id), locked: true)).ShouldContain("disabled");
        Dropdown(await Back(SlotSite.LinkedTo(_garden.Id))).ShouldNotContain("disabled");
    }

    [Fact]
    public void Save_links_the_mount_to_the_chosen_site()
    {
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(_garden.Id) });
        var view = View();
        view.OpenPoleClock();

        view.SiteDraft = _hilltop.Id;

        SiteName().ShouldBe("Garden");
        view.SavePoleClock().ShouldBeTrue();
        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(_hilltop.Id));
        SiteName().ShouldBe("Hilltop");
    }

    [Fact]
    public void Cancel_and_a_save_with_no_choice_leave_the_site_alone()
    {
        var own = SlotSite.Of(new CustomSite { Name = "Camp", LatitudeDeg = 50, LongitudeDeg = 1 });
        _h.Configure(1, s => s with { Site = own });
        var view = View();
        view.OpenPoleClock();
        view.SiteDraft = _hilltop.Id;
        view.CancelPoleClock();
        view.OpenPoleClock();

        view.SiteDraft.ShouldBeNull();
        view.SavePoleClock().ShouldBeTrue();

        _h.Settings.GetSlot(1).Site.ShouldBe(own);
    }

    // Another window can delete a site after it was picked here, or the one the mount is linked to.
    [Fact]
    public void A_site_deleted_since_it_was_picked_is_not_linked()
    {
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(_garden.Id) });
        var view = new PolarTabViewModel(new Web.SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, _h.Sites);
        view.OpenPoleClock();
        view.SiteDraft = _hilltop.Id;
        _h.Sites.Delete(_hilltop.Id);

        view.SavePoleClock().ShouldBeFalse();

        view.PoleClockError.ShouldNotBeNull().ShouldContain("deleted");
        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(_garden.Id));
        view.SiteDraft.ShouldBeNull();
        view.SavePoleClock().ShouldBeTrue();
    }

    [Fact]
    public async Task A_mount_whose_site_is_gone_does_not_show_another_as_its_own()
    {
        var dropdown = Dropdown(await Back(SlotSite.LinkedTo(999)));

        dropdown.ShouldContain("<option value selected>");
    }

    // A site's name is as long as it is: the box is as wide as what it offers.
    [Fact]
    public void The_dropdowns_on_the_polar_cards_fit_what_they_offer()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "GS.Mounts.sln"))) root = Path.GetDirectoryName(root)!;

        File.ReadAllText(Path.Combine(root, "src", "GS.Mounts.WebUI", "wwwroot", "app.css")).ShouldContain(
            ".cards .polar-flip .card-options label:not(.check) > select { width: auto; flex: 0 1 auto; max-width: 100%; }");
    }

    private static async Task<string> Drawn<T>(Dictionary<string, object?> with) where T : IComponent
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        return System.Net.WebUtility.HtmlDecode(await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(with))).ToHtmlString()));
    }
}
