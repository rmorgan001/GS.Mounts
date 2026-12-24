using System.Globalization;
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using GS.Mounts.WebUI.ViewModels.Wizard;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A mount that stops using a saved site, but stays where it was, keeps the site's horizon profile.</summary>
public sealed class SiteHorizonKeptTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly int _yard;

    // Trees to the east, 20 degrees up.
    private static readonly HorizonPoint[] Trees = [new(0, 0), new(90, 20), new(180, 0)];

    public SiteHorizonKeptTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _lifetime = new(_h.Clock, false, () => false, () => null, () => { });
        _yard = _h.Sites.Create(new SiteInput("Yard", 48, 11, 500, Horizon: Trees)).Id;
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(_yard) });
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
        CultureInfo.CurrentCulture = _culture;
    }

    private SlotSetup Slots => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel Setup() => new(Slots, 1, _h.Sites);

    private double East => _h.Sites.HorizonAltitude(_h.Settings.GetSlot(1).Site, 90);

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        return telescope;
    }

    [Fact]
    public void Deleting_the_site_leaves_the_mount_its_horizon()
    {
        _h.Sites.Delete(_yard, SiteDeleteMode.DetachSlotsToCustom);

        _h.Settings.GetSlot(1).Site!.Mode.ShouldBe(SiteMode.Custom);
        East.ShouldBe(20);
    }

    [Fact]
    public void A_client_changing_the_height_leaves_the_horizon()
    {
        var telescope = Telescope();

        telescope.SiteElevation = 520;

        _h.Settings.GetSlot(1).Site!.Mode.ShouldBe(SiteMode.Custom);
        East.ShouldBe(20);
    }

    [Fact]
    public void A_client_moving_the_mount_elsewhere_drops_the_horizon()
    {
        var telescope = Telescope();

        telescope.SiteLatitude = 49;

        East.ShouldBe(0);
    }

    [Fact]
    public void Own_values_at_the_same_spot_keep_the_horizon_through_later_saves()
    {
        var view = Setup();
        view.SiteChoice = "";
        view.Save().ShouldBeTrue(view.ErrorMessage);
        East.ShouldBe(20);

        view.Elevation = "520";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        East.ShouldBe(20);
    }

    [Fact]
    public void Own_values_at_another_place_have_a_flat_horizon()
    {
        var view = Setup();
        view.SiteChoice = "";
        view.Latitude = "49";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        East.ShouldBe(0);
    }

    [Fact]
    public void A_new_site_made_from_own_values_takes_the_horizon_with_it()
    {
        _h.Sites.Delete(_yard, SiteDeleteMode.DetachSlotsToCustom);
        var view = Setup();
        view.SiteName = "Yard again";

        view.SaveAsNewSite().ShouldBeTrue(view.ErrorMessage);

        _h.Sites.GetAll().ShouldHaveSingleItem().Horizon.ShouldBe(Trees);
        East.ShouldBe(20);
    }

    [Fact]
    public void The_wizard_typing_the_same_spot_for_this_mount_keeps_the_horizon()
    {
        _h.Sites.Delete(_yard, SiteDeleteMode.DetachSlotsToCustom);
        var view = new SetupWizardViewModel(Slots, new WizardMemory(), _h.Sites, 1,
            () => new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc), null);

        view.TypeSite("Yard", "48", "11", "510");

        _h.Sites.HorizonAltitude(view.Draft.Settings.Site, 90).ShouldBe(20);
    }
}
