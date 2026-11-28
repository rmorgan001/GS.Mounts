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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Import;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Infrastructure.Sites;
using GS.Mounts.Infrastructure.Tests.Fakes;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The imported site becomes a saved one (docs/specs/sites.md, GSServer import).</summary>
public sealed class GsServerImportSiteTests : IDisposable
{
    private const string Imported = "Imported from GSServer";

    private readonly TempDirectory _folder = new();
    private readonly SettingsService _settings;
    private readonly SiteManager _sites;
    private bool _running;

    public GsServerImportSiteTests()
    {
        _settings = new SettingsService(_folder.File("data"));
        _settings.WatchSessions(_ => _running);
        _sites = new SiteManager(_folder.File("data"), _settings);
    }

    public void Dispose() => _folder.Dispose();

    private sealed class NoMonitor : IMonitor
    {
        public bool Wants(MonitorDevice device, MonitorCategory category, MonitorType type) => false;
        public void Log(MonitorDevice device, MonitorCategory category, MonitorType type, int slot, string message,
            string method = "") { }
        public void Pulse(PulseEntry pulse) { }
    }

    private GsServerImport Import => new(
        _settings, new NoMonitor(), _ => _running, _folder.File("local"), [_folder.File("install")], sites: _sites);

    // The fixture's site is 33.5 south, 151.25 east, 42.5 m.
    private IImportPreview Preview() => Import.PreviewContent(
        1, "user.config", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "GsServerFixtures", "user.config")));

    private static ImportChange SiteRow(IImportPreview preview) =>
        preview.Groups.Single(g => g.Group == ImportGroup.Site).Changes.Single(c => c.Field == "Saved site");

    [Fact]
    public void A_new_place_becomes_a_new_saved_site_that_the_slot_links_to()
    {
        var preview = Preview();
        SiteRow(preview).ShouldBe(new ImportChange("Saved site", "not set", $"new site {Imported}"));
        _sites.GetAll().ShouldBeEmpty(); // looking changes nothing

        Import.Apply(preview, [ImportGroup.Site]);

        var made = _sites.GetAll().ShouldHaveSingleItem();
        (made.Name, made.LatitudeDeg, made.LongitudeDeg, made.ElevationM).ShouldBe((Imported, -33.5, 151.25, 42.5));
        _settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(made.Id));
    }

    [Theory]
    [InlineData(-33.5, 151.25, 42.5)]
    [InlineData(-33.5000009, 151.2500009, 43.5)] // just within a millionth of a degree and a metre
    public void A_matching_site_is_linked_instead(double latitude, double longitude, double elevation)
    {
        var id = _sites.Create(new SiteInput("Home", latitude, longitude, elevation)).Id;
        var preview = Preview();
        SiteRow(preview).Imported.ShouldBe("linked to Home");

        Import.Apply(preview, [ImportGroup.Site]);

        _sites.GetAll().Count.ShouldBe(1);
        _settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(id));
    }

    [Theory]
    [InlineData(-33.500002, 151.25, 42.5)]
    [InlineData(-33.5, 151.250002, 42.5)]
    [InlineData(-33.5, 151.25, 43.6)]
    public void A_site_a_little_further_off_does_not_match(double latitude, double longitude, double elevation)
    {
        _sites.Create(new SiteInput("Near", latitude, longitude, elevation));

        Import.Apply(Preview(), [ImportGroup.Site]);

        _sites.GetAll().Count.ShouldBe(2);
    }

    [Fact]
    public void A_taken_name_is_numbered()
    {
        _sites.Create(new SiteInput(Imported, 1, 2, 3));
        _sites.Create(new SiteInput("imported from gsserver (2)", 4, 5, 6));

        Import.Apply(Preview(), [ImportGroup.Site]);

        _sites.GetAll().ShouldContain(s => s.Name == $"{Imported} (3)" && s.LatitudeDeg == -33.5);
    }

    [Fact]
    public void Other_groups_leave_a_link_as_it_is_and_make_no_site()
    {
        var id = _sites.Create(new SiteInput("Home", 10, 20, 30)).Id;
        _settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(id) });

        Import.Apply(Preview(), [ImportGroup.Guiding, ImportGroup.Park]);

        _settings.GetSlot(1).Site.ShouldBe(SlotSite.LinkedTo(id));
        _settings.GetSlot(1).GuideRates.ShouldNotBeNull();
        _sites.GetAll().Count.ShouldBe(1);
    }

    [Fact]
    public void The_preview_compares_with_the_linked_sites_values()
    {
        var id = _sites.Create(new SiteInput("Home", 10, 20, 30)).Id;
        _settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(id) });

        var changes = Preview().Groups.Single(g => g.Group == ImportGroup.Site).Changes;

        changes.ShouldContain(new ImportChange("Latitude", "10", "-33.5"));
        changes.ShouldContain(c => c.Field == "Saved site" && c.Current == "linked to Home");
    }

    [Fact]
    public void A_refused_import_leaves_no_site_behind()
    {
        _running = true;

        Should.Throw<SettingsException>(() =>
            Import.Apply(Preview(), [ImportGroup.Site, ImportGroup.Connection]));

        _sites.GetAll().ShouldBeEmpty();
        _settings.GetSlot(1).Site.ShouldBeNull();
    }
}
