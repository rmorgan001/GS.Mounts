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
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Slots and their sites: links, clients' changes, and the pages (docs/specs/sites.md).</summary>
public sealed class SiteSlotTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public SiteSlotTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _lifetime = new(_h.Clock, false, () => false, () => null, () => { });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
        CultureInfo.CurrentCulture = _culture;
    }

    private int Garden => _h.Sites.Create(new SiteInput("Garden", 48, 11, 500)).Id;

    private void Link(int slot, int site) => _h.Configure(slot, s => s with { Site = SlotSite.LinkedTo(site) });

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        return telescope;
    }

    private SlotDirectory Directory => new(_h.Slots, _h.Settings, sites: _h.Sites);

    private SlotSetupViewModel Setup(int slot = 1) =>
        new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), slot, _h.Sites);

    // What a program's push saved: the slot's own copy, and the saved site it used before.
    [Fact]
    public void A_site_typed_again_with_the_same_values_keeps_the_site_it_came_from()
    {
        var pushed = SlotSite.Of(new CustomSite { LatitudeDeg = 48, LongitudeDeg = 11, ElevationM = 500 }) with
        {
            SiteBefore = Garden
        };
        _h.Configure(1, s => s with { Site = pushed });
        var view = Setup();

        view.Latitude = "48.0";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Site.ShouldBe(pushed);

        view.Latitude = "49";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Site!.SiteBefore.ShouldBeNull();
    }

    // ---- Linked slots ----------------------------------------------------------------------------------

    [Fact]
    public void A_linked_slot_uses_the_sites_values_and_follows_its_changes()
    {
        var id = Garden;
        Link(1, id);
        Link(2, id);
        var telescope = Telescope();
        _h.Slots[2].Connect(1);
        telescope.SiteLatitude.ShouldBe(48);

        _h.Sites.Update(id, new SiteInput("Garden", 49, 12, 510));

        // A poll that is taking up a change at that moment takes this one up too, a moment later.
        SessionHarness.Until(() => telescope.SiteLatitude == 49, "the site's new values");
        telescope.SiteElevation.ShouldBe(510);
        var site = new ObservingSite(49, 12, 510);
        SessionHarness.Until(() => _h.Slots[2].Mount.Options.Site == site, "the new values in the other slot");
    }

    [Fact]
    public void A_change_during_a_slew_applies_when_it_ends()
    {
        var id = Garden;
        Link(1, id);
        var telescope = Telescope();
        telescope.Tracking = true;
        telescope.SlewToCoordinatesAsync((telescope.SiderealTime + 20) % 24, 30);

        _h.Sites.Update(id, new SiteInput("Garden", 49, 11, 500));
        telescope.SiteLatitude.ShouldBe(48);

        telescope.AbortSlew();
        SessionHarness.Until(() => telescope.SiteLatitude == 49, "the new site");
    }

    [Fact]
    public void A_slot_whose_site_is_gone_cannot_connect_and_the_overview_says_so()
    {
        Link(1, 42);

        Should.Throw<SlotNotConfiguredException>(() => _h.Slots[1].Connect(1))
            .Message.ShouldContain("choose a site");
        Directory.Warning.ShouldNotBeNull().ShouldContain("GS Mount 1");

        Link(1, Garden);
        _h.Slots[1].Connect(1);
        Directory.Warning.ShouldBeNull();
    }

    [Fact]
    public void Detaching_a_connected_slot_leaves_it_where_it_was()
    {
        var id = Garden;
        Link(1, id);
        var telescope = Telescope();

        _h.Sites.Delete(id, SiteDeleteMode.DetachSlotsToCustom);

        telescope.SiteLatitude.ShouldBe(48);
        _h.Settings.GetSlot(1).Site!.Mode.ShouldBe(SiteMode.Custom);
        Directory.Warning.ShouldBeNull();
    }

    // ---- Clients ---------------------------------------------------------------------------------------

    [Fact]
    public void A_client_changing_a_linked_site_gives_the_slot_its_own_copy()
    {
        var id = Garden;
        Link(1, id);
        var telescope = Telescope();

        telescope.SiteLongitude = 13;

        telescope.SiteLongitude.ShouldBe(13);
        telescope.SiteLatitude.ShouldBe(48);
        var site = _h.Settings.GetSlot(1).Site!;
        site.Mode.ShouldBe(SiteMode.Custom);
        PushedSiteName.Is(site.Custom!.Name).ShouldBeTrue(site.Custom.Name);
        site.Custom.ShouldBe(new CustomSite
        {
            Name = site.Custom.Name, LatitudeDeg = 48, LongitudeDeg = 13, ElevationM = 500
        });
        site.SiteBefore.ShouldBe(id);
        _h.Sites.Get(id)!.LongitudeDeg.ShouldBe(11); // the shared site is not the client's to change
        _h.Slots[1].SitePushes.Standing!.ClientName.ShouldStartWith("ASCOM client");
        Directory.Panel(1).Read().SitePush.ShouldNotBeNull().Client.ShouldStartWith("ASCOM client");
    }

    [Fact]
    public void A_client_may_change_latitude_and_elevation_of_its_own_site()
    {
        var telescope = Telescope();

        telescope.SiteLatitude = 52;
        telescope.SiteElevation = 80;

        telescope.SiteLatitude.ShouldBe(52);
        telescope.SiteElevation.ShouldBe(80);
        // It was the slot's own already, and is told of all the same.
        _h.Slots[1].SitePushes.Standing.ShouldNotBeNull();
    }

    // Applications often write the site on connecting; writing what is there already changes nothing.
    [Fact]
    public void Writing_the_present_value_leaves_the_link_alone()
    {
        var id = Garden;
        Link(1, id);
        var telescope = Telescope();

        telescope.SiteLatitude = 48;

        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(id));
    }

    // A program that keeps fewer figures writes a slightly different number for the same place.
    [Fact]
    public void A_client_writing_the_same_place_rounded_leaves_the_link_alone()
    {
        var id = _h.Sites.Create(new SiteInput("Dome", 48.13724, 11.575549, 519.4)).Id;
        Link(1, id);
        var telescope = Telescope();

        telescope.SiteLatitude = 48.137;
        telescope.SiteLongitude = 11.5755;
        telescope.SiteElevation = 519;

        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(id));
        _h.Slots[1].SitePushes.Standing.ShouldBeNull();
    }

    [Theory]
    [InlineData(48.1377, 519.4)]
    [InlineData(48.13724, 521)]
    public void A_client_writing_more_than_rounding_away_gets_its_own_copy(double latitude, double elevation)
    {
        var id = _h.Sites.Create(new SiteInput("Dome", 48.13724, 11.575549, 519.4)).Id;
        Link(1, id);
        var telescope = Telescope();

        telescope.SiteLatitude = latitude;
        telescope.SiteElevation = elevation;

        _h.Settings.GetSlot(1).Site!.Mode.ShouldBe(SiteMode.Custom);
    }

    [Fact]
    public void A_slots_own_site_takes_exactly_what_a_client_writes()
    {
        var telescope = Telescope();

        telescope.SiteLatitude = 51.5001;

        telescope.SiteLatitude.ShouldBe(51.5001);
    }

    [Fact]
    public void A_client_is_refused_where_the_slot_does_not_allow_it()
    {
        _h.Configure(1, s => s with { AllowClientSiteChanges = false });
        var telescope = Telescope();

        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteLatitude = 10);
        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteLongitude = 10);
        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteElevation = 10);
        telescope.SiteLatitude.ShouldBe(51.5);
    }

    [Fact]
    public void A_value_out_of_range_is_refused()
    {
        var telescope = Telescope();

        Should.Throw<InvalidValueException>(() => telescope.SiteLatitude = 90.1);
        Should.Throw<InvalidValueException>(() => telescope.SiteLongitude = -180.1);
        Should.Throw<InvalidValueException>(() => telescope.SiteElevation = 10001);
        Should.Throw<InvalidValueException>(() => telescope.SiteElevation = -501);
        telescope.SiteLatitude.ShouldBe(51.5);
    }

    // ---- Slot setup ------------------------------------------------------------------------------------

    [Fact]
    public void Setup_offers_the_sites_and_links_the_one_chosen()
    {
        var id = Garden;
        var view = Setup();
        view.Sites.ShouldHaveSingleItem().Name.ShouldBe("Garden");
        view.SiteChoice.ShouldBe(""); // its own values

        view.SiteChoice = $"{id}";
        view.IsLinked.ShouldBeTrue();
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(id));
        Setup().SiteChoice.ShouldBe($"{id}");
    }

    [Fact]
    public void Going_from_a_saved_site_to_custom_starts_from_its_values()
    {
        Link(1, Garden);
        var view = Setup();

        view.SiteChoice = "";

        view.Latitude.ShouldBe("48");
        view.Longitude.ShouldBe("11");
        view.Elevation.ShouldBe("500");
        view.SiteName.ShouldBe("Garden");
        view.Longitude = "12";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).Site!.Custom!.LongitudeDeg.ShouldBe(12);
    }

    [Fact]
    public void Custom_values_can_be_saved_as_a_new_site_which_is_then_linked()
    {
        var view = Setup();
        view.SiteName = "Hill";
        view.Latitude = "10:30:00 N";

        view.SaveAsNewSite().ShouldBeTrue(view.ErrorMessage);

        var made = _h.Sites.GetAll().ShouldHaveSingleItem();
        (made.Name, made.LatitudeDeg).ShouldBe(("Hill", 10.5));
        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(made.Id));
        view.SiteChoice.ShouldBe($"{made.Id}");
    }

    [Fact]
    public void A_new_site_needs_a_name_of_its_own()
    {
        _ = Garden;
        var view = Setup();
        view.SiteName = "garden";

        view.SaveAsNewSite().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("name");
        _h.Sites.GetAll().Count.ShouldBe(1);
    }

    // A program's push named the copy, and its user has saved that once already.
    [Fact]
    public void A_pushed_name_that_is_taken_is_saved_with_a_number()
    {
        const string pushed = "Site (12-29 16-42-05)";
        _h.Sites.Create(new SiteInput(pushed, 48, 11, 500));
        var view = Setup();
        view.SiteName = pushed;

        view.SaveAsNewSite().ShouldBeTrue(view.ErrorMessage);

        var made = _h.Sites.GetAll().Single(s => s.Name == $"{pushed} (2)");
        _h.Settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(made.Id));
    }

    [Fact]
    public void Setup_shows_that_a_linked_site_is_gone_and_can_replace_it()
    {
        Link(1, 42);

        var view = Setup();

        view.SiteMissing.ShouldBeTrue();
        view.SiteChoice = $"{Garden}";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        view.SiteMissing.ShouldBeFalse();
    }

    [Fact]
    public void Setup_keeps_the_switch_for_clients_changes()
    {
        var view = Setup();
        view.AllowClientSiteChanges.ShouldBeTrue();

        view.AllowClientSiteChanges = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).AllowClientSiteChanges.ShouldBeFalse();
    }

    // ---- The sites page --------------------------------------------------------------------------------

    [Fact]
    public void The_sites_page_lists_each_site_both_ways_with_its_slots()
    {
        var id = Garden;
        Link(3, id);

        var row = new SitesViewModel(_h.Sites).Rows.ShouldHaveSingleItem();

        row.Id.ShouldBe(id);
        row.Name.ShouldBe("Garden");
        row.Decimal.ShouldBe("48°, 11°");
        row.Dms.ShouldBe("48° 00′ 00.0″ N, 11° 00′ 00.0″ E");
        row.Elevation.ShouldBe("500 m");
        row.Slots.ShouldBe([3]);
    }

    [Fact]
    public void A_site_is_added_and_edited_on_the_page()
    {
        var view = new SitesViewModel(_h.Sites);
        view.Add();
        view.Editing.ShouldBeTrue();
        view.Name = "Hill";
        view.Latitude = "33:54:00 S";
        view.Longitude = "180";
        view.Elevation = "12";
        view.LatitudeAlso.ShouldBe("33° 54′ 00.0″ S");

        view.Save().ShouldBeTrue(view.ErrorMessage);

        view.Editing.ShouldBeFalse();
        var id = view.Rows.ShouldHaveSingleItem().Id;
        view.Edit(id);
        view.Name.ShouldBe("Hill");
        view.Longitude.ShouldBe("-180");
        view.Name = "Peak";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Sites.Get(id)!.Name.ShouldBe("Peak");
    }

    [Fact]
    public void Each_bad_field_is_marked_and_nothing_saved()
    {
        var view = new SitesViewModel(_h.Sites);
        view.Add();
        view.Latitude = "north";
        view.Longitude = "200";
        view.Elevation = "high";

        view.Save().ShouldBeFalse();

        view.FieldErrors.Keys.ShouldBe(["Name", "LatitudeDeg", "LongitudeDeg", "ElevationM"], ignoreOrder: true);
        view.Editing.ShouldBeTrue();
        _h.Sites.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void Deleting_a_site_in_use_offers_to_give_the_slots_copies()
    {
        var id = Garden;
        Link(2, id);
        var view = new SitesViewModel(_h.Sites);

        view.Delete(id);

        view.InUse.ShouldNotBeNull().Slots.ShouldBe([2]);
        view.Rows.Count.ShouldBe(1);
        view.CancelDelete();
        view.InUse.ShouldBeNull();
        view.Delete(id);
        view.DetachAndDelete();
        view.Rows.ShouldBeEmpty();
        _h.Settings.GetSlot(2).Site!.Mode.ShouldBe(SiteMode.Custom);
    }

    [Fact]
    public void A_site_nobody_uses_is_deleted_at_once()
    {
        var id = Garden;
        var view = new SitesViewModel(_h.Sites);

        view.Delete(id);

        view.InUse.ShouldBeNull();
        view.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_page_is_served_and_the_setup_page_offers_the_sites()
    {
        Link(1, Garden);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock),
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), sites: _h.Sites);
        using var client = new HttpClient { BaseAddress = host.Address };

        var sites = WebUtility.HtmlDecode(await client.GetStringAsync("/sites"));
        var setup = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        sites.ShouldContain("Garden");
        sites.ShouldContain("href=\"sites\"");
        setup.ShouldContain("Garden");
        setup.ShouldContain("Custom");
    }
}
