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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A site's horizon on the Sites page, and where a slot's drift alignment reads it.</summary>
public sealed class SiteHorizonTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SitesViewModel Form()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var view = new SitesViewModel(_h.Sites);
        view.Add();
        (view.Name, view.Latitude, view.Longitude, view.Elevation) = ("Roof", "51.5", "-1.25", "100");
        return view;
    }

    [Fact]
    public void Lines_typed_into_the_table_are_saved_as_the_sites_horizon()
    {
        var view = Form();
        view.AddHorizonRow();
        view.AddHorizonRow();
        view.AddHorizonRow();
        (view.Horizon[0].Azimuth, view.Horizon[0].Altitude) = ("180", "5");
        (view.Horizon[1].Azimuth, view.Horizon[1].Altitude) = ("90", "20");

        view.Save().ShouldBeTrue("an empty line is left out");

        _h.Sites.GetAll().Single().Horizon.ShouldBe([new HorizonPoint(90, 20), new HorizonPoint(180, 5)]);
        view.Rows.Single().HorizonPoints.ShouldBe(2);
    }

    [Fact]
    public void A_line_that_cannot_be_read_stops_the_save_and_says_which()
    {
        var view = Form();
        view.AddHorizonRow();
        (view.Horizon[0].Azimuth, view.Horizon[0].Altitude) = ("90", "high");

        view.Save().ShouldBeFalse();

        view.FieldErrors[nameof(SiteInput.Horizon)].ShouldContain("high");
        _h.Sites.GetAll().ShouldBeEmpty();
    }

    [Fact]
    public void A_point_the_manager_refuses_comes_back_under_the_horizon()
    {
        var view = Form();
        view.AddHorizonRow();
        (view.Horizon[0].Azimuth, view.Horizon[0].Altitude) = ("90", "95");

        view.Save().ShouldBeFalse();

        view.FieldErrors[nameof(SiteInput.Horizon)].ShouldContain("95");
    }

    [Fact]
    public void Editing_a_site_shows_its_horizon_and_saving_without_changes_keeps_it()
    {
        var id = _h.Sites.Create(new SiteInput("Roof", 51.5, -1.25, 100, Horizon: [new(270, 30), new(90, 12.5)])).Id;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var view = new SitesViewModel(_h.Sites);

        view.Edit(id);

        view.Horizon.Select(r => (r.Azimuth, r.Altitude)).ShouldBe([("90", "12.5"), ("270", "30")]);
        view.Save().ShouldBeTrue();
        _h.Sites.Get(id)!.Horizon.ShouldBe([new HorizonPoint(90, 12.5), new HorizonPoint(270, 30)]);
    }

    [Fact]
    public void Removing_every_line_clears_the_horizon()
    {
        var id = _h.Sites.Create(new SiteInput("Roof", 51.5, -1.25, 100, Horizon: [new(90, 12)])).Id;
        var view = new SitesViewModel(_h.Sites);
        view.Edit(id);

        view.RemoveHorizonRow(view.Horizon[0]);
        view.Save().ShouldBeTrue();

        _h.Sites.Get(id)!.Horizon.ShouldBeNull();
    }

    [Fact]
    public void A_file_replaces_the_table_and_a_bad_one_leaves_it_alone_with_its_reason()
    {
        var view = Form();
        view.AddHorizonRow();
        (view.Horizon[0].Azimuth, view.Horizon[0].Altitude) = ("1", "2");

        view.ImportHorizon("# trees\n0 10\n180 0\n").ShouldBeTrue();
        view.Horizon.Select(r => (r.Azimuth, r.Altitude)).ShouldBe([("0", "10"), ("180", "0")]);

        view.ImportHorizon("0 10\nnonsense here\n").ShouldBeFalse();
        view.FieldErrors[nameof(SiteInput.Horizon)].ShouldContain("Line 2");
        view.Horizon.Count.ShouldBe(2);
    }

    [Fact]
    public void The_export_is_the_points_that_can_be_read_and_reads_back()
    {
        var view = Form();
        view.HorizonFile.ShouldBeNull();
        view.AddHorizonRow();
        view.AddHorizonRow();
        view.AddHorizonRow();
        (view.Horizon[0].Azimuth, view.Horizon[0].Altitude) = ("200", "7.5");
        (view.Horizon[1].Azimuth, view.Horizon[1].Altitude) = ("20", "oops");
        (view.Horizon[2].Azimuth, view.Horizon[2].Altitude) = ("10", "3");

        HorizonProfile.Parse(view.HorizonFile!).ShouldBe([new HorizonPoint(10, 3), new HorizonPoint(200, 7.5)]);
        view.HorizonPreview.Count.ShouldBe(2);
    }

    [Fact]
    public void A_slot_linked_to_the_site_reads_its_horizon_and_one_with_its_own_values_reads_flat()
    {
        var id = _h.Sites.Create(new SiteInput("Roof", 51.5, -1.25, 100, Horizon: [new(90, 20), new(270, 4)])).Id;
        _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(id) });
        _h.Settings.UpdateSlot(2, s => s with { Site = SlotSite.Of(CustomSite.From(new ObservingSite(51.5, -1.25, 100))) });

        _h.Sites.HorizonAltitude(_h.Settings.GetSlot(1).Site, 90).ShouldBe(20);
        _h.Sites.HorizonAltitude(_h.Settings.GetSlot(1).Site, 270).ShouldBe(4);
        _h.Sites.HorizonAltitude(_h.Settings.GetSlot(2).Site, 90).ShouldBe(0);
    }

    [Fact]
    public void Deleting_the_site_for_a_slot_leaves_it_with_the_horizon_of_the_spot()
    {
        var id = _h.Sites.Create(new SiteInput("Roof", 51.5, -1.25, 100, Horizon: [new(90, 20)])).Id;
        _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(id) });

        _h.Sites.Delete(id, SiteDeleteMode.DetachSlotsToCustom);

        _h.Sites.HorizonAltitude(_h.Settings.GetSlot(1).Site, 90).ShouldBe(20);
    }
}
