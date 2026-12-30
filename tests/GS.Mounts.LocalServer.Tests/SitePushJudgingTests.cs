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
using GS.Mounts.Infrastructure.Phd;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// A site written by an ASCOM client, five seconds after its last value: linked to the saved site it matches, or looked
/// at for what is wrong with it.
/// </summary>
public sealed class SitePushJudgingTests : IDisposable
{
    private const string PushName = "Site (12-29 16-42-05)";

    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 15, 42, 5, TimeSpan.Zero));
    private readonly Site _garden;
    private readonly Site _hill;
    private readonly SlotManager _slots;
    // Kept: a telescope that nothing holds any more is collected, and its client disconnects.
    private readonly List<ITelescopeV4> _telescopes = [];
    private int _reached;

    public SitePushJudgingTests()
    {
        Zone(1);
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

    private SlotSite Slot => _h.Settings.GetSlot(1).Site!;

    private SitePush? Standing => Session.SitePushes.Standing;

    private bool Slewing => Session.Mount.Layer.Slewing;

    private void Zone(int hours) => _time.SetLocalTimeZone(
        TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(hours), null, null));

    private void Seconds(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _slots, _h.Monitor, _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        _telescopes.Add(telescope);
        return telescope;
    }

    private static void Push(ITelescopeV4 telescope, double latitude, double longitude, double elevation)
    {
        telescope.SiteLatitude = latitude;
        telescope.SiteLongitude = longitude;
        telescope.SiteElevation = elevation;
    }

    private void Choose(int id) => _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(id) });

    private void ShouldBeACopy()
    {
        Slot.Mode.ShouldBe(SiteMode.Custom);
        Slot.Custom!.Name.ShouldBe(PushName);
    }

    private void StartSlew()
    {
        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 0.01));
        Slewing.ShouldBeTrue();
    }

    private string Client(ITelescopeV4 telescope) =>
        "ASCOM client " + ((Telescope1)telescope).InstanceId.ToString(CultureInfo.InvariantCulture);

    private (MonitorType, string)[] Said() =>
    [
        .. _h.Monitor.Entries.Where(e => e.Message.StartsWith("Site: ", StringComparison.Ordinal))
            .Select(e => (e.Type, e.Message))
    ];

    // ---- What is made of it ----------------------------------------------------------------------------

    [Fact]
    public void A_push_that_matches_a_saved_site_links_the_mount_to_it()
    {
        Push(Telescope(), 49.1002, 11.2, 510.5);

        Seconds(5);

        Slot.ShouldBe(SlotSite.LinkedTo(_hill.Id));
        var push = Standing.ShouldNotBeNull();
        (push.Judged, push.LinkedTo).ShouldBe((true, "Hill"));
        // Though it is over 50 km from the garden.
        push.Warnings.Any.ShouldBeFalse();
    }

    [Fact]
    public void Nothing_is_judged_before_5_seconds_after_the_last_value()
    {
        var telescope = Telescope();
        telescope.SiteLatitude = 49.1;
        Seconds(4);
        telescope.SiteLongitude = 11.2;
        Seconds(4);
        telescope.SiteElevation = 510;

        Seconds(4.9);
        Standing.ShouldNotBeNull().Judged.ShouldBeFalse();
        ShouldBeACopy();

        Seconds(0.1);
        Slot.ShouldBe(SlotSite.LinkedTo(_hill.Id));
    }

    [Fact]
    public void Over_50_km_is_warned_of_and_kept()
    {
        Telescope().SiteLatitude = 40;

        Seconds(5);

        ShouldBeACopy();
        Standing.ShouldNotBeNull().Warnings.ShouldBe(new SiteWarnings(890, false, null));
    }

    [Fact]
    public void Zero_zero_is_warned_of_and_kept()
    {
        Push(Telescope(), 0, 0, 0);

        Seconds(5);

        ShouldBeACopy();
        Standing.ShouldNotBeNull().Warnings.Zero.ShouldBeTrue();
    }

    [Fact]
    public void A_reversed_longitude_is_warned_of_and_kept()
    {
        Zone(-7);
        Choose(_h.Sites.Create(new SiteInput("Ranch", 40, -105, 1600)).Id);

        Telescope().SiteLongitude = 105;
        Seconds(5);

        Slot.Custom.ShouldNotBeNull().LongitudeDeg.ShouldBe(105);
        Standing.ShouldNotBeNull().Warnings.SuggestedLongitude.ShouldBe(-105);
    }

    [Fact]
    public void A_site_near_by_is_neither_linked_nor_warned_of()
    {
        Telescope().SiteLatitude = 48.1;

        Seconds(5);

        ShouldBeACopy();
        var push = Standing.ShouldNotBeNull();
        push.Judged.ShouldBeTrue();
        push.Warnings.Any.ShouldBeFalse();
    }

    [Fact]
    public void Of_two_matching_sites_the_one_used_before_wins()
    {
        var twin = _h.Sites.Create(new SiteInput("Twin", 49.1002, 11.2, 510));
        Choose(twin.Id);
        var telescope = Telescope();

        telescope.SiteLatitude = 40;
        // Hill's own values.
        telescope.SiteLatitude = 49.1;
        Seconds(5);

        Slot.ShouldBe(SlotSite.LinkedTo(twin.Id));
    }

    [Fact]
    public void Of_two_matching_sites_with_neither_used_before_the_nearest_wins()
    {
        var twin = _h.Sites.Create(new SiteInput("Twin", 49.1002, 11.2, 510));

        Push(Telescope(), 49.1002, 11.2, 510);
        Seconds(5);

        Slot.ShouldBe(SlotSite.LinkedTo(twin.Id));
    }

    // The first push is judged in the second row only. The copy it left is where the second one begins.
    [Theory]
    [InlineData(true, 2, 40.001, 890)]
    [InlineData(false, 66, 40.001, 890)]
    [InlineData(true, 2, 48.001, null)]
    public void A_second_push_is_measured_from_the_saved_site_and_not_from_the_first_ones_copy(
        bool anotherClient, double secondsLater, double latitude, int? km)
    {
        var first = Telescope();
        var second = anotherClient ? Telescope() : first;
        first.SiteLatitude = 40;
        Seconds(secondsLater);

        second.SiteLatitude = latitude;
        Seconds(5);

        var push = Standing.ShouldNotBeNull();
        push.FromValues.LatitudeDeg.ShouldBe(40, "it is a push of its own");
        (push.Judged, push.Warnings.MovedKm).ShouldBe((true, km));
        Said()[^1].Item2.Contains("moved 890 km from Garden (saved site 1)").ShouldBe(km is not null);
    }

    [Fact]
    public void A_push_on_a_mount_with_typed_values_is_measured_from_those_values()
    {
        _h.Configure(1, s => s with { Site = new ObservingSite(48, 11, 500) });

        Telescope().SiteLatitude = 40;
        Seconds(5);

        Standing.ShouldNotBeNull().Warnings.MovedKm.ShouldBe(890);
        Said()[^1].Item2.ShouldEndWith("moved 890 km");
    }

    // ---- What linking waits for ------------------------------------------------------------------------

    [Fact]
    public void Linking_waits_for_the_end_of_a_slew()
    {
        var telescope = Telescope();
        StartSlew();
        Push(telescope, 49.1, 11.2, 510);

        Seconds(5);
        ShouldBeACopy();
        Seconds(30);
        ShouldBeACopy();
        // What the push changed, and not once for each look.
        Said().Length.ShouldBe(1);
        Standing.ShouldNotBeNull().Judged.ShouldBeFalse();
        Slewing.ShouldBeTrue("the mount moved throughout");

        Session.Command(layer => layer.MoveAxis(Axis.Axis1, 0));
        SessionHarness.Until(() => !Slewing, "the mount to stop");
        Seconds(1);
        Slot.ShouldBe(SlotSite.LinkedTo(_hill.Id));
    }

    [Fact]
    public void Linking_waits_for_the_end_of_a_drift_alignment()
    {
        Push(Telescope(), 49.1, 11.2, 510);
        Session.Command(layer => layer.Tracking = true);
        Session.Drift.Start(DriftStage.Azimuth).ShouldBeTrue();
        SessionHarness.Until(() => Volatile.Read(ref _reached) == 1, "the stage to reach for PHD2");

        Seconds(5);
        ShouldBeACopy();
        Session.DriftRunning.ShouldBeTrue("the stage ran throughout");

        Session.Drift.Stop();
        SessionHarness.Until(() => !Session.DriftRunning, "the stage to end");
        SessionHarness.Until(() => !Slewing, "the mount to be still");
        Seconds(1);
        Slot.ShouldBe(SlotSite.LinkedTo(_hill.Id));
    }

    [Fact]
    public void A_warning_does_not_wait_for_a_slew()
    {
        var telescope = Telescope();
        StartSlew();
        telescope.SiteLatitude = 40;

        Seconds(5);

        Standing.ShouldNotBeNull().Warnings.MovedKm.ShouldBe(890);
        Slewing.ShouldBeTrue("the mount moved throughout");
    }

    [Fact]
    public void The_site_deleted_while_linking_waits_is_not_linked()
    {
        var telescope = Telescope();
        StartSlew();
        Push(telescope, 49.1, 11.2, 510);
        Seconds(5);

        _h.Sites.Delete(_hill.Id);
        Seconds(1);

        ShouldBeACopy();
        Standing.ShouldNotBeNull().Judged.ShouldBeTrue();
    }

    [Fact]
    public void The_site_edited_away_while_linking_waits_is_not_linked()
    {
        var telescope = Telescope();
        StartSlew();
        Push(telescope, 49.1, 11.2, 510);
        Seconds(5);

        _h.Sites.Update(_hill.Id, new SiteInput("Hill", 49.2, 11.2, 510));
        Seconds(1);

        ShouldBeACopy();
        Standing.ShouldNotBeNull().Judged.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_disconnected_meanwhile_is_still_judged()
    {
        var telescope = Telescope();
        Push(telescope, 49.1, 11.2, 510);
        telescope.Connected = false;

        Seconds(5);

        Slot.ShouldBe(SlotSite.LinkedTo(_hill.Id));
    }

    // ---- Changed again ---------------------------------------------------------------------------------

    [Fact]
    public void A_site_chosen_on_a_page_meanwhile_is_left_alone()
    {
        Push(Telescope(), 49.1, 11.2, 510);
        Choose(_garden.Id);

        Seconds(5);

        Slot.ShouldBe(SlotSite.LinkedTo(_garden.Id));
        Said()[^1].ShouldBe((MonitorType.Information,
            $"Site: not judged | {PushName}: the mount's site was changed since"));
    }

    [Fact]
    public void A_push_does_not_stand_again_when_the_user_chooses_the_site_it_was_linked_to()
    {
        Push(Telescope(), 49.1, 11.2, 510);
        Seconds(5);
        Slot.ShouldBe(SlotSite.LinkedTo(_hill.Id));

        // Nobody looks at the push between the two.
        Choose(_garden.Id);
        Choose(_hill.Id);

        Standing.ShouldBeNull();
    }

    [Fact]
    public void The_same_client_changing_it_again_after_the_link_keeps_its_name_and_is_judged_again()
    {
        var telescope = Telescope();
        Push(telescope, 49.1, 11.2, 510);
        Seconds(5);
        Slot.ShouldBe(SlotSite.LinkedTo(_hill.Id));

        Seconds(15);
        telescope.SiteLatitude = 49.3;
        ShouldBeACopy();
        var push = Standing.ShouldNotBeNull();
        (push.Judged, push.LinkedTo).ShouldBe((false, null));

        Seconds(5);
        Standing.ShouldNotBeNull().Judged.ShouldBeTrue();
    }

    // The site is the user's, and is saved; only nothing more is made of it.
    [Fact]
    public void Nothing_is_judged_once_the_session_has_ended()
    {
        ISiteManager sites = _h.Sites;
        var pushes = Session.SitePushes;
        void Write(Func<CustomSite, CustomSite> change) =>
            pushes.Change(1, _h.Settings, s => sites.OwnCopy(s.Site)!, change).ShouldBeTrue();
        Write(own => own with { LatitudeDeg = 49.1, LongitudeDeg = 11.2 });

        _slots.Dispose();
        Write(own => own with { ElevationM = 510 });
        pushes.Standing.ShouldBeNull();
        Seconds(5);

        ShouldBeACopy();
        Slot.Custom!.ElevationM.ShouldBe(510);
    }

    // On a timer's thread it would end the server. Here the clock runs the timer on the thread of the test.
    [Fact]
    public void A_failure_while_linking_is_logged_and_not_thrown()
    {
        Push(Telescope(), 49.1, 11.2, 510);
        _h.Settings.SlotChanged += (_, _) => throw new InvalidOperationException("The listener failed");

        Should.NotThrow(() => Seconds(5));

        // It was saved all the same: the log says so before it says what failed, and the push is known by it.
        Said()[^2..].ShouldBe(
        [
            (MonitorType.Information, $"Site: judged | {PushName} matches Hill (saved site 2): linked"),
            (MonitorType.Warning, "Site: judging failed | The listener failed")
        ]);
        Standing.ShouldNotBeNull().LinkedTo.ShouldBe("Hill");
    }

    // ---- The log ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(49.1, 11.2, 510, "49.1, 11.2, 510 m", MonitorType.Information,
        " matches Hill (saved site 2): linked")]
    [InlineData(40, -50.123456, 500, "40, -50.12346, 500 m", MonitorType.Warning,
        " warned: moved 4839 km from Garden (saved site 1); longitude looks reversed, 50.12346 expected")]
    [InlineData(48.1, 11.1, 510, "48.1, 11.1, 510 m", MonitorType.Information,
        ": no saved site matches, nothing to warn of")]
    public void The_log_has_one_line_for_the_push_and_one_for_what_was_judged(
        double latitude, double longitude, double elevation, string now, MonitorType type, string judged)
    {
        var telescope = Telescope();
        Push(telescope, latitude, longitude, elevation);

        Seconds(5);

        Said().ShouldBe(
        [
            (MonitorType.Information, $"Site: changed by {Client(telescope)} | "
                                      + $"Was: Garden (saved site 1), 48, 11, 500 m | Now: {PushName}, {now}"),
            (type, $"Site: judged | {PushName}{judged}")
        ]);
    }
}
