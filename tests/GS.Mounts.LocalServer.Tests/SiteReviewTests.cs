using System.Globalization;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by the review of the Sites spec, 2026-12-23.</summary>
public sealed class SiteReviewTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public SiteReviewTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private int Site() => _h.Sites.Create(new SiteInput("Field", 48, 2, 100, 10, [new HorizonPoint(0, 10)])).Id;

    // Two pages open on one site: each writes what was changed on it, and leaves what the other saved.
    [Fact]
    public void A_later_save_does_not_put_back_what_another_page_changed()
    {
        var id = Site();
        var first = new SitesViewModel(_h.Sites);
        var second = new SitesViewModel(_h.Sites);
        first.Edit(id);
        second.Edit(id);

        second.Latitude = "49.5";
        second.Elevation = "250";
        second.Temperature = "15";
        second.AddHorizonRow();
        (second.Horizon[^1].Azimuth, second.Horizon[^1].Altitude) = ("90", "20");
        second.Save().ShouldBeTrue();

        first.Name = "Back field";
        first.Save().ShouldBeTrue();

        var saved = _h.Sites.Get(id)!;
        saved.Name.ShouldBe("Back field");
        (saved.LatitudeDeg, saved.LongitudeDeg, saved.ElevationM, saved.TemperatureC).ShouldBe((49.5, 2, 250, 15));
        saved.Horizon!.Count.ShouldBe(2);
    }

    [Fact]
    public void What_was_changed_on_this_page_is_saved_over_the_other()
    {
        var id = Site();
        var first = new SitesViewModel(_h.Sites);
        var second = new SitesViewModel(_h.Sites);
        first.Edit(id);
        second.Edit(id);
        second.Latitude = "49.5";
        second.Save().ShouldBeTrue();

        first.Latitude = "47";
        first.Horizon.Clear();
        first.Save().ShouldBeTrue();

        var saved = _h.Sites.Get(id)!;
        saved.LatitudeDeg.ShouldBe(47);
        (saved.Horizon?.Count ?? 0).ShouldBe(0);
    }
}
