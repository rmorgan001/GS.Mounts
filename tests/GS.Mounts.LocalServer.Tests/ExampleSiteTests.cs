using System.Globalization;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.WebUI.ViewModels;
using GS.Mounts.WebUI.ViewModels.Wizard;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// The site a new installation starts with is for trying the simulator: a real mount put in its place does not keep it.
/// </summary>
public sealed class ExampleSiteTests
{
    private readonly WizardSetup _setup = new();
    private readonly WizardSites _sites = new();
    private readonly SlotSite _example;

    public ExampleSiteTests()
    {
        var site = _sites.Create(new SiteInput(ExampleSite.Name, ExampleSite.LatitudeDeg, ExampleSite.LongitudeDeg,
            ExampleSite.ElevationM));
        _example = SlotSite.LinkedTo(site.Id);
        _setup.Slots[1] = new SlotSettings { Slot = 1, DriverId = "Simulator", Site = _example };
    }

    private SetupWizardViewModel Wizard() => new(_setup, new WizardMemory(), _sites, 1,
        () => new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc), null);

    private SlotSetupViewModel Setup() => new(_setup, 1, _sites);

    private void Stands(SlotSite site) => _setup.Slots[1] = _setup.Slots[1] with { Site = site };

    [Fact]
    public void The_wizard_takes_it_away_when_a_real_mount_is_chosen()
    {
        var view = Wizard();

        view.SetDriver("SkyWatcher");

        view.Draft.Settings.Site.ShouldBeNull();
        view.ExampleSiteRemoved.ShouldBeTrue();
    }

    [Fact]
    public void The_wizard_brings_it_back_with_the_simulator()
    {
        var view = Wizard();
        view.SetDriver("SkyWatcher");

        view.SetDriver("Simulator");

        view.Draft.Settings.Site.ShouldBe(_example);
        view.ExampleSiteRemoved.ShouldBeFalse();
    }

    [Fact]
    public void The_wizard_keeps_any_other_site()
    {
        var mine = SlotSite.Of(new CustomSite { LatitudeDeg = 48, LongitudeDeg = 2 });
        Stands(mine);
        var view = Wizard();

        view.SetDriver("SkyWatcher");

        view.Draft.Settings.Site.ShouldBe(mine);
        view.ExampleSiteRemoved.ShouldBeFalse();
    }

    [Fact]
    public void Setup_takes_it_away_when_a_real_mount_is_chosen_and_saves_no_site()
    {
        var view = Setup();

        view.DriverId = "SkyWatcher";

        view.SiteChoice.ShouldBeEmpty();
        view.Latitude.ShouldBeEmpty();
        view.ExampleSiteRemoved.ShouldBeTrue();
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _setup.Slots[1].Site.ShouldBeNull();
    }

    [Fact]
    public void Setup_brings_it_back_with_the_simulator()
    {
        var view = Setup();
        view.DriverId = "SkyWatcher";

        view.DriverId = "Simulator";

        view.SiteChoice.ShouldNotBeEmpty();
        view.ExampleSiteRemoved.ShouldBeFalse();
    }

    [Fact]
    public void Setup_keeps_a_site_chosen_on_the_page()
    {
        var other = _sites.Create(new SiteInput("Field", 48, 2, 100));
        var view = Setup();
        view.SiteChoice = other.Id.ToString(CultureInfo.InvariantCulture);

        view.DriverId = "SkyWatcher";

        view.SiteChoice.ShouldBe(other.Id.ToString(CultureInfo.InvariantCulture));
        view.ExampleSiteRemoved.ShouldBeFalse();
    }
}
