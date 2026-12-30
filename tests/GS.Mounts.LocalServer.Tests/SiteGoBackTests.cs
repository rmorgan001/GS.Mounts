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
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Web;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Going back to the saved site a mount used before an ASCOM client changed its site.</summary>
public sealed class SiteGoBackTests : IDisposable
{
    private const string PushName = "Site (12-29 16-42-05)";
    private const string NoSite = "There is no saved site to go back to";

    private readonly SessionHarness _h = new(new KeptParkFactory(new SimulatorDriverFactory()));
    private readonly ServerLifetime _lifetime;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 16, 42, 5, TimeSpan.Zero));
    private readonly Site _garden;
    private readonly Site _hill;
    private readonly SlotManager _slots;
    // Kept: a telescope that nothing holds any more is collected, and its client disconnects.
    private readonly List<ITelescopeV4> _telescopes = [];
    private int _reached;

    public SiteGoBackTests()
    {
        _time.SetLocalTimeZone(TimeZoneInfo.Utc);
        // No PHD2 is reached for: a drift alignment waits for it until it is stopped.
        _h.Phd = async (_, token) =>
        {
            Interlocked.Increment(ref _reached);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new PhdException("PHD2 did not answer");
        };
        _lifetime = new(_h.Clock, false, () => false, () => null, () => { });
        _garden = _h.Sites.Create(new SiteInput("Garden", 48, 11, 500));
        _hill = _h.Sites.Create(new SiteInput("Hill", 49.1, 11.2, 510));
        _h.Configure(1, s => s with { Site = SlotSite.LinkedTo(_garden.Id) });
        _slots = new SlotManager(_h.Services with { SiteTime = _time });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _lifetime.Dispose();
        _h.Dispose();
    }

    private MountSession Session => _slots[1];

    private SlotSite? Slot => _h.Settings.GetSlot(1).Site;

    private IMountPanel Panel => new SlotDirectory(_slots, _h.Settings, sites: _h.Sites, monitor: _h.Monitor).Panel(1);

    private SitePushView? Push => Panel.Read().SitePush;

    private (string? GoBackTo, SiteGoBackBar Bar) Button
    {
        get
        {
            var push = Push.ShouldNotBeNull();
            return (push.GoBackTo, push.Bar);
        }
    }

    private void Seconds(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _slots, _h.Monitor, _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        _telescopes.Add(telescope);
        return telescope;
    }

    // Hill's own values.
    private static void PushHill(ITelescopeV4 telescope)
    {
        telescope.SiteLatitude = 49.1;
        telescope.SiteLongitude = 11.2;
        telescope.SiteElevation = 510;
    }

    private void Choose(int id) => _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(id) });

    private void Park()
    {
        Session.Command(layer => { _ = layer.Park(); });
        var layer = Session.Mount.Layer;
        SessionHarness.Until(() => layer.AtPark && !layer.Slewing, "the mount to park");
        SessionHarness.Until(() => _h.Settings.GetSlot(1).Park.AtPark, "the park to be saved");
    }

    private void ShouldBeRefused(string why)
    {
        var before = Slot;
        Should.Throw<SettingsException>(() => Panel.GoBackToSavedSite()).Message.ShouldBe(why);
        Slot.ShouldBe(before);
        // Refused, and not ended.
        Push.ShouldNotBeNull();
    }

    private void ShouldGoBack()
    {
        Button.ShouldBe(("Garden", SiteGoBackBar.None));
        Panel.GoBackToSavedSite();
        Slot.ShouldBe(SlotSite.LinkedTo(_garden.Id));
    }

    // ---- Back ------------------------------------------------------------------------------------------

    [Fact]
    public void Go_back_links_the_mount_to_the_saved_site_and_ends_the_notice()
    {
        PushHill(Telescope());
        Seconds(5);
        Push.ShouldNotBeNull().LinkedTo.ShouldBe("Hill");

        ShouldGoBack();

        Push.ShouldBeNull();
        Session.Mount.Options.Site.LatitudeDegrees.ShouldBe(48);

        // The user chooses the site it was linked to: that is no program's doing.
        Choose(_hill.Id);
        Push.ShouldBeNull();
    }

    [Fact]
    public void Go_back_uses_the_saved_site_as_it_is_now()
    {
        Telescope().SiteLatitude = 40;
        _h.Sites.Update(_garden.Id, new SiteInput("Orchard", 48.2, 11.1, 520));

        Push.ShouldNotBeNull().GoBackTo.ShouldBe("Orchard");
        Panel.GoBackToSavedSite();

        Session.Mount.Options.Site.ShouldBe(new ObservingSite(48.2, 11.1, 520));
    }

    [Fact]
    public void A_second_push_still_goes_back_to_the_saved_site()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 40;
        Seconds(61);
        Push.ShouldNotBeNull().Warnings.MovedKm.ShouldBe(890);
        telescope.SiteLatitude = 41;
        Push.ShouldNotBeNull().Name.ShouldBe("Site (12-29 16-43-06)");
        Seconds(5);

        ShouldGoBack();
    }

    [Fact]
    public void A_push_waiting_to_be_judged_is_not_after_going_back()
    {
        PushHill(Telescope());
        Seconds(2);

        ShouldGoBack();
        Seconds(10);

        Slot.ShouldBe(SlotSite.LinkedTo(_garden.Id));
    }

    // ---- While it is off -------------------------------------------------------------------------------

    [Fact]
    public void Go_back_is_off_while_slewing()
    {
        Telescope().SiteLatitude = 40;
        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 0.01));

        Button.ShouldBe(("Garden", SiteGoBackBar.Slewing));
        ShouldBeRefused("The mount is slewing");
        // It is still judged: a warning does not wait for the slew.
        Seconds(5);
        Push.ShouldNotBeNull().Warnings.Any.ShouldBeTrue();

        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));
        SessionHarness.Until(() => !Session.Mount.Layer.Slewing, "the mount to stop");
        ShouldGoBack();
    }

    [Fact]
    public void Go_back_is_off_while_parked()
    {
        Telescope().SiteLatitude = 40;
        Park();

        Button.ShouldBe(("Garden", SiteGoBackBar.Parked));
        ShouldBeRefused("The mount is parked: unpark it first");

        Session.Command(layer => layer.Unpark());
        SessionHarness.Until(() => !Session.Mount.Layer.Slewing, "the mount to be still");
        ShouldGoBack();
    }

    [Fact]
    public void Go_back_is_off_while_a_drift_alignment_runs()
    {
        Telescope().SiteLatitude = 40;
        Session.Command(layer => layer.Tracking = true);
        Session.Drift.Start(DriftStage.Azimuth).ShouldBeTrue();
        SessionHarness.Until(() => Volatile.Read(ref _reached) == 1, "the stage to reach for PHD2");

        Button.ShouldBe(("Garden", SiteGoBackBar.DriftAlignment));
        ShouldBeRefused("A drift alignment is running");

        Session.Drift.Stop();
        SessionHarness.Until(() => !Session.DriftRunning, "the stage to end");
        SessionHarness.Until(() => !Session.Mount.Layer.Slewing, "the mount to be still");
        ShouldGoBack();
    }

    // A simulator is not left parked: it is switched on afresh at home.
    [Theory]
    [InlineData("Kept", true)]
    [InlineData("Simulator", false)]
    public void Go_back_is_off_for_a_mount_parked_and_disconnected(string driver, bool off)
    {
        _h.Settings.UpdateSlot(1, s => s with { DriverId = driver });
        var telescope = Telescope();
        telescope.SiteLatitude = 40;
        Park();
        telescope.Connected = false;
        SessionHarness.Until(() => !Session.IsOpen, "the mount to close");

        if (off)
        {
            Button.ShouldBe(("Garden", SiteGoBackBar.Parked));
            ShouldBeRefused("The mount is parked: unpark it first");
        }
        else
        {
            ShouldGoBack();
        }
    }

    // ---- Nothing to go back to -------------------------------------------------------------------------

    [Fact]
    public void There_is_no_button_without_a_saved_site_before()
    {
        _h.Settings.UpdateSlot(1, s => s with { Site = new ObservingSite(51.5, 0, 0) });

        Telescope().SiteLatitude = 40;

        Button.ShouldBe((null, SiteGoBackBar.None));
        ShouldBeRefused(NoSite);
    }

    [Fact]
    public void There_is_no_button_when_the_saved_site_was_deleted()
    {
        Telescope().SiteLatitude = 40;
        Push.ShouldNotBeNull().GoBackTo.ShouldBe("Garden");

        _h.Sites.Delete(_garden.Id);

        Button.ShouldBe((null, SiteGoBackBar.None));
        ShouldBeRefused(NoSite);
    }

    [Fact]
    public void There_is_no_button_when_the_match_is_the_site_used_before()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 40;
        telescope.SiteLatitude = 48;
        Seconds(5);
        Push.ShouldNotBeNull().LinkedTo.ShouldBe("Garden");

        Button.ShouldBe((null, SiteGoBackBar.None));
        ShouldBeRefused(NoSite);
    }

    [Fact]
    public void There_is_one_when_it_is_another()
    {
        PushHill(Telescope());
        Seconds(5);

        Push.ShouldNotBeNull().LinkedTo.ShouldBe("Hill");
        Button.ShouldBe(("Garden", SiteGoBackBar.None));
    }

    [Fact]
    public void A_session_that_has_ended_goes_back_nowhere()
    {
        Telescope().SiteLatitude = 40;
        var pushes = Session.SitePushes;
        var left = Slot;

        _slots.Dispose();

        Should.Throw<SettingsException>(pushes.GoBack).Message.ShouldBe(NoSite);
        Slot.ShouldBe(left);
    }

    // ---- The log ---------------------------------------------------------------------------------------

    // Pressed before the push is judged, so that what was undone is said first, and nothing is judged after.
    [Fact]
    public void Going_back_has_one_line_in_the_log()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 40;
        var client = "ASCOM client " + ((Telescope1)telescope).InstanceId.ToString(CultureInfo.InvariantCulture);
        Seconds(2);

        Panel.GoBackToSavedSite();
        Seconds(10);

        _h.Monitor.Entries.Where(e => e.Message.StartsWith("Site: ", StringComparison.Ordinal))
            .Select(e => (e.Type, e.Message)).ShouldBe(
            [
                (MonitorType.Information, $"Site: changed by {client} | "
                                          + $"Was: Garden (saved site 1), 48, 11, 500 m | "
                                          + $"Now: {PushName}, 40, 11, 500 m"),
                (MonitorType.Information, $"Site: go back | {PushName} to Garden (saved site 1)")
            ]);
    }
}
