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
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A site written by an ASCOM client: one name for each push, and the push that still stands.</summary>
public sealed class SitePushTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 16, 42, 5, TimeSpan.Zero));
    private readonly Site _garden;
    private SlotManager _slots;
    // Kept: a telescope that nothing holds any more is collected, and its client disconnects.
    private readonly List<ITelescopeV4> _telescopes = [];

    public SitePushTests()
    {
        _time.SetLocalTimeZone(TimeZoneInfo.Utc);
        _lifetime = new(_h.Clock, false, () => false, () => null, () => { });
        // With a horizon, which the settings give back as another list each time they are read.
        _garden = _h.Sites.Create(new SiteInput(
            "Garden", 48, 11, 500, Horizon: [new HorizonPoint(0, 0), new(90, 20), new(180, 0)]));
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(_garden.Id) });
        _slots = new SlotManager(_h.Services with { SiteTime = _time });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _lifetime.Dispose();
        _h.Dispose();
    }

    private SlotSite Site => _h.Settings.GetSlot(1).Site!;

    private string? Name => Site.Custom?.Name;

    private SitePush? Standing => _slots[1].SitePushes.Standing;

    private ITelescopeV4 Telescope(ISettingsService? settings = null)
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _slots, _h.Monitor, settings ?? _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        _telescopes.Add(telescope);
        return telescope;
    }

    private void Seconds(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

    // ---- The name --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0, "Site (12-29 16-42-05)")]
    [InlineData(2, "Site (12-29 18-42-05)")]
    public void A_push_is_named_after_the_computers_date_and_time(int hoursAhead, string name)
    {
        _time.SetLocalTimeZone(TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(hoursAhead), null, null));

        Telescope().SiteLatitude = 49.1;

        Name.ShouldBe(name);
        Standing.ShouldNotBeNull().Name.ShouldBe(name);
    }

    [Fact]
    public void Three_calls_over_a_change_of_second_have_one_name()
    {
        var telescope = Telescope();

        telescope.SiteLatitude = 49.1;
        Seconds(1);
        telescope.SiteLongitude = 12.2;
        Seconds(1);
        telescope.SiteElevation = 620;

        Site.Custom.ShouldBe(new CustomSite
        {
            Name = "Site (12-29 16-42-05)", LatitudeDeg = 49.1, LongitudeDeg = 12.2, ElevationM = 620
        });
        var push = Standing.ShouldNotBeNull();
        push.Values.ShouldBe(Site.Custom);
        // What was there before the first of the three.
        push.From.ShouldBe(SlotSite.LinkedTo(_garden.Id));
        (push.FromValues.Name, push.FromValues.LatitudeDeg).ShouldBe(("Garden", 48));
    }

    [Fact]
    public void Three_calls_across_midnight_have_one_name()
    {
        _time.SetUtcNow(new DateTimeOffset(2026, 12, 29, 23, 59, 59, TimeSpan.Zero));
        var telescope = Telescope();

        telescope.SiteLatitude = 49.1;
        Seconds(1);
        telescope.SiteLongitude = 12.2;
        Seconds(1);
        telescope.SiteElevation = 620;

        Name.ShouldBe("Site (12-29 23-59-59)");
    }

    // Only the height changes, so the copy keeps the garden's horizon, and the push is known again with it.
    [Fact]
    public void A_change_within_60_seconds_keeps_the_name_and_a_later_one_has_a_new_one()
    {
        var telescope = Telescope();
        telescope.SiteElevation = 510;

        Seconds(60);
        telescope.SiteElevation = 520;
        Name.ShouldBe("Site (12-29 16-42-05)");
        Site.Custom!.Horizon.ShouldNotBeNull();

        Seconds(1);
        telescope.SiteElevation = 530;
        Name.ShouldBe("Site (12-29 16-43-06)");
    }

    [Fact]
    public void Two_clients_have_a_name_each()
    {
        var first = Telescope();
        var second = Telescope();
        first.SiteLatitude = 49.1;

        Seconds(1);
        second.SiteLongitude = 12.2;

        Name.ShouldBe("Site (12-29 16-42-06)");
        Standing.ShouldNotBeNull().Client.ShouldBe(((Telescope1)second).InstanceId);
    }

    [Fact]
    public void A_client_that_connects_again_within_60_seconds_keeps_its_name()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 49.1;

        telescope.Connected = false;
        Seconds(10);
        telescope.Connected = true;
        telescope.SiteLongitude = 12.2;

        Name.ShouldBe("Site (12-29 16-42-05)");
        Site.Custom!.LongitudeDeg.ShouldBe(12.2);
    }

    // ---- What changes nothing --------------------------------------------------------------------------

    [Fact]
    public void The_same_values_again_change_nothing()
    {
        var telescope = Telescope();
        var other = Telescope();
        telescope.SiteLatitude = 49.1;

        // Judged by then, and found to match nothing.
        Seconds(10);
        var (site, push) = (Site, Standing.ShouldNotBeNull());
        telescope.SiteLatitude = 49.1;
        // Another client's change would have a name of its own.
        other.SiteLatitude = 49.1;
        // Another write may make a change needless between ChangeSite's look and the save.
        _slots[1].SitePushes.Change(99, _h.Settings, s => s.Site!.Custom!, own => own with { LatitudeDeg = 49.1 })
            .ShouldBeFalse();

        Site.ShouldBe(site);
        Standing.ShouldBeSameAs(push);
    }

    [Fact]
    public void A_rounding_write_on_a_linked_site_changes_nothing()
    {
        Telescope().SiteLatitude = 48.0002;

        Site.ShouldBe(SlotSite.LinkedTo(_garden.Id));
        Standing.ShouldBeNull();
    }

    [Fact]
    public void A_refused_write_does_not_rename()
    {
        var telescope = Telescope();
        _h.Settings.UpdateSlot(1, s => s with { AllowClientSiteChanges = false });
        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteLatitude = 49.1);
        _h.Settings.UpdateSlot(1, s => s with { AllowClientSiteChanges = true });
        Should.Throw<InvalidValueException>(() => telescope.SiteLatitude = 90.1);

        Site.ShouldBe(SlotSite.LinkedTo(_garden.Id));
        Standing.ShouldBeNull();
    }

    [Fact]
    public void The_saved_site_is_untouched()
    {
        var telescope = Telescope();

        telescope.SiteLatitude = 49.1;
        telescope.SiteElevation = 620;

        // Name, values and the time it was last changed.
        _h.Sites.Get(_garden.Id).ShouldBe(_garden);
        Site.Mode.ShouldBe(SiteMode.Custom);
    }

    [Fact]
    public void A_save_that_fails_leaves_no_push()
    {
        var settings = new TestSettings(_h.Settings) { Full = true };
        var telescope = Telescope(settings);

        Should.Throw<Exception>(() => telescope.SiteLatitude = 49.1).Message.ShouldContain("The disk is full");
        Site.ShouldBe(SlotSite.LinkedTo(_garden.Id));
        Standing.ShouldBeNull();

        settings.Full = false;
        Seconds(5);
        telescope.SiteLatitude = 49.1;
        Name.ShouldBe("Site (12-29 16-42-10)");

        // The push before it goes on standing: the site is still what that one left.
        var push = Standing.ShouldNotBeNull();
        settings.Full = true;
        Should.Throw<Exception>(() => telescope.SiteLongitude = 12.2);
        Standing.ShouldBeSameAs(push);
    }

    // ---- While it is saved -----------------------------------------------------------------------------

    // The pages and the alert watcher may look while those told of the save are still at work.
    [Fact]
    public void A_push_stands_while_its_second_call_is_being_saved()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 49.1;
        SitePush? seen = null;
        _h.Settings.SlotChanged += (_, _) => seen = Standing;

        Seconds(1);
        telescope.SiteLongitude = 12.2;

        seen.ShouldNotBeNull().Name.ShouldBe("Site (12-29 16-42-05)");
        (seen.Values.LatitudeDeg, seen.Values.LongitudeDeg).ShouldBe((49.1, 12.2));
    }

    // A page that knows of the push before, and is held up until the client's next call has run to its end.
    [Fact]
    public void A_push_is_found_by_a_reader_held_up_between_its_two_reads()
    {
        var settings = new TestSettings(_h.Settings);
        // On its own, so that nothing but the reader reads these settings.
        using var pushes = new SitePushes(
            _h.Services with { Settings = settings, SiteTime = _time }, 1, () => false, () => false, _ => false);
        ISiteManager sites = _h.Sites;
        pushes.Change(1, _h.Settings, s => sites.OwnCopy(s.Site)!, own => own with { LatitudeDeg = 49.1 });
        settings.BeforeRead = () => pushes.Change(
            1, _h.Settings, s => sites.OwnCopy(s.Site)!, own => own with { LongitudeDeg = 12.2 });

        var seen = pushes.Standing;

        settings.BeforeRead.ShouldBeNull();
        seen.ShouldNotBeNull().Values.LongitudeDeg.ShouldBe(12.2);
    }

    [Fact]
    public void A_push_that_was_saved_stands_though_a_listener_of_the_save_fails()
    {
        var telescope = Telescope();
        EventHandler<int> fails = (_, _) => throw new System.InvalidOperationException("The listener failed");
        _h.Settings.SlotChanged += fails;

        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteLatitude = 49.1)
            .Message.ShouldContain("The listener failed");

        Name.ShouldBe("Site (12-29 16-42-05)");
        Standing.ShouldNotBeNull().Values.LatitudeDeg.ShouldBe(49.1);

        _h.Settings.SlotChanged -= fails;
        Seconds(5);
        telescope.SiteLongitude = 12.2;
        Name.ShouldBe("Site (12-29 16-42-05)");
    }

    // ---- What it came from, and its end ----------------------------------------------------------------

    [Fact]
    public void The_site_before_is_carried_through_a_second_push()
    {
        var first = Telescope();
        var second = Telescope();
        first.SiteLatitude = 49.1;
        Site.SiteBefore.ShouldBe(_garden.Id);

        Seconds(1);
        second.SiteLatitude = 49.2;
        Site.SiteBefore.ShouldBe(_garden.Id);

        // As after a restart: nothing is known but what the settings hold.
        _slots.Dispose();
        _slots = new SlotManager(_h.Services with { SiteTime = _time });
        Standing.ShouldBeNull();
        Seconds(1);
        Telescope().SiteLatitude = 49.3;

        Name.ShouldBe("Site (12-29 16-42-07)");
        Site.SiteBefore.ShouldBe(_garden.Id);
        Standing.ShouldNotBeNull().SiteBefore.ShouldBe(_garden.Id);
    }

    [Fact]
    public void A_page_changing_the_site_ends_the_push()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 49.1;

        // As the Setup page saves values of the mount's own.
        _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.Of(s.Site!.Custom! with { LongitudeDeg = 12 }) });
        Standing.ShouldBeNull();

        Seconds(5);
        telescope.SiteElevation = 620;
        Name.ShouldBe("Site (12-29 16-42-10)");
    }

    /// <summary>
    /// Settings that cannot be saved while the disk is full: a change is worked out, then lost. Something can be made
    /// to happen before the next read.
    /// </summary>
    private sealed class TestSettings(ISettingsService inner) : ISettingsService
    {
        public bool Full { get; set; }

        /// <summary>Done once, before the next read of a slot is answered.</summary>
        public Action? BeforeRead { get; set; }

        public ServerSettings Server => inner.Server;
        public string? Warning => inner.Warning;
        public bool IsReadOnly => inner.IsReadOnly;

        public event EventHandler<int>? SlotChanged
        {
            add => inner.SlotChanged += value;
            remove => inner.SlotChanged -= value;
        }

        public event EventHandler? ServerChanged
        {
            add => inner.ServerChanged += value;
            remove => inner.ServerChanged -= value;
        }

        public SlotSettings GetSlot(int slot)
        {
            var first = BeforeRead;
            BeforeRead = null;
            first?.Invoke();
            return inner.GetSlot(slot);
        }

        public void UpdateSlot(int slot, SlotSettings settings) => inner.UpdateSlot(slot, settings);

        public SlotSettings UpdateSlot(int slot, Func<SlotSettings, SlotSettings> change) =>
            inner.UpdateSlot(slot, s =>
            {
                var changed = change(s);
                return Full ? throw new SettingsException("The disk is full") : changed;
            });

        public void UpdateServer(ServerSettings settings) => inner.UpdateServer(settings);

        public void WatchSessions(Func<int, bool> isRunning) => inner.WatchSessions(isRunning);
    }
}
