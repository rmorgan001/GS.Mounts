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
using System.Collections.Concurrent;
using ASCOM;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by the review of 2026-11-28.</summary>
public sealed class SecondReviewTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;

    public SecondReviewTests() => _lifetime = new(_h.Clock, false, () => false, () => null, () => { });

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(
            new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock) { Sites = _h.Sites });
        telescope.Connected = true;
        return telescope;
    }

    // ---- A button whose stop fails ---------------------------------------------------------------------

    private sealed class Panel : IMountPanel
    {
        public ConcurrentQueue<double> Moves { get; } = new();
        public int StopFailures;
        public bool StartFails;

        public MountPanelState Read() => new(1, "", false, false, 0, default, null, false, null, null, null, null, []);

        public void MoveAxis(Axis axis, double degreesPerSecond)
        {
            if (degreesPerSecond != 0 && StartFails) throw new System.InvalidOperationException("too fast");
            Moves.Enqueue(degreesPerSecond);
            if (degreesPerSecond == 0 && Interlocked.Decrement(ref StopFailures) >= 0)
                throw new TimeoutException("no answer to the stop");
        }

        public void Connect() { }
        public void Disconnect() { }
        public void SetTracking(bool on) { }
        public void SetTrackingRate(TrackingRate rate) { }
        public void Slew(EquatorialCoordinates target) { }
        public void Sync(EquatorialCoordinates position) { }
        public void Abort() { }
        public void EmergencyStop() { }
        public long Stops => 0;
        public void ChoosePark(string? name) { }
        public void SaveParkPosition(string? previous, ParkPosition park) { }
        public void DeleteParkPosition(string name) { }
        public bool WouldFlip(EquatorialCoordinates target) => false;
        public void Park() { }
        public void Unpark() { }
        public void SetPark() { }
        public void FindHome() { }
        public void AutoHome(int maximumDegrees, int declinationOffsetDegrees) { }
        public void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond) { }
    }

    [Fact]
    public async Task A_stop_that_fails_is_sent_again_when_the_page_lets_go()
    {
        var panel = new Panel { StopFailures = 1 };
        var view = new MountDashboardViewModel(panel);
        await view.StartMove(Axis.Axis1, 1);

        await view.StopMove(Axis.Axis1);
        view.ErrorMessage.ShouldNotBeNull();
        await view.ReleaseMoves();

        panel.Moves.Count(m => m == 0).ShouldBe(2);
        await view.ReleaseMoves();
        panel.Moves.Count(m => m == 0).ShouldBe(2); // it got through
    }

    [Fact]
    public async Task Releasing_a_button_leaves_the_reason_it_was_refused()
    {
        var view = new MountDashboardViewModel(new Panel { StartFails = true });

        await view.StartMove(Axis.Axis1, 1);
        await view.StopMove(Axis.Axis1);

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("too fast");
    }

    // ---- A client writing the site ---------------------------------------------------------------------

    [Fact]
    public void A_client_cannot_change_the_site_of_a_mount_under_API_control()
    {
        _h.Configure(1, s => s with { ControlMode = ControlMode.ApiExclusive });
        var telescope = Telescope();

        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.SiteLatitude = 10)
            .Message.ShouldContain("API control");
        Should.NotThrow(() => telescope.SiteLatitude = 51.5); // changes nothing

        telescope.SiteLatitude.ShouldBe(51.5);
        _h.Settings.GetSlot(1).Site!.Custom!.LatitudeDeg.ShouldBe(51.5);
    }

    [Fact]
    public void Nor_while_the_computer_sleeps()
    {
        var telescope = Telescope();
        _h.Slots[1].Mount.ShouldNotBeNull();
        _h.Slots[1].EmergencyShutdown(TimeSpan.FromSeconds(1));

        Should.Throw<Exception>(() => telescope.SiteLongitude = 10);

        _h.Settings.GetSlot(1).Site!.Custom!.LongitudeDeg.ShouldBe(0);
    }

    // ASCOM's range of elevation starts at -300; both it and a saved site's end at 10000.
    [Theory]
    [InlineData(-301)]
    [InlineData(-500)]
    [InlineData(10001)]
    public void An_elevation_outside_what_both_allow_is_refused(double elevation)
    {
        var telescope = Telescope();

        Should.Throw<InvalidValueException>(() => telescope.SiteElevation = elevation);
        telescope.SiteElevation.ShouldBe(0);
    }

    [Theory]
    [InlineData(-300)]
    [InlineData(10000)]
    public void The_ends_of_ASCOMs_range_are_taken(double elevation)
    {
        var telescope = Telescope();

        telescope.SiteElevation = elevation;

        _h.Settings.GetSlot(1).Site!.Custom!.ElevationM.ShouldBe(elevation);
        SettingsValidator.Validate(_h.Settings.GetSlot(1));
    }

    [Theory]
    [InlineData(ControlMode.AscomOnly)]
    [InlineData(ControlMode.Shared)]
    public void A_client_may_change_the_site_where_ASCOM_may_command_the_mount(ControlMode mode)
    {
        _h.Configure(1, s => s with { ControlMode = mode });
        var telescope = Telescope();

        telescope.SiteLatitude = 10;

        telescope.SiteLatitude.ShouldBe(10);
    }

    // ---- Park settings and travel under a connected mount ----------------------------------------------

    [Fact]
    [Trait("Category", "Slow")]
    public void A_new_park_position_is_the_one_a_connected_mount_goes_to()
    {
        _h.Configure(1, s => s with
        {
            Park = new ParkSettings
            {
                Name = "Wall",
                Positions = [new ParkPosition("Wall", new(80, 80)), new ParkPosition("Roof", new(70, 60))]
            }
        });
        var telescope = Telescope();

        _h.Settings.UpdateSlot(1, s => s with { Park = s.Park with { Name = "Roof", TrackAfterUnpark = false } });
        telescope.Park();
        SessionHarness.Until(() => telescope.AtPark, "the park", 60);

        var state = _h.Slots[1].Mount.State.Current;
        state.Axis1.Degrees.ShouldBe(70, 0.1);
        state.Axis2.Degrees.ShouldBe(60, 0.1);
        _h.Slots[1].Mount.Options.TrackAfterUnpark.ShouldBeFalse();
        GC.KeepAlive(telescope);
    }

    [Fact]
    public void New_axis_travel_applies_to_a_connected_mount()
    {
        _h.Configure(1, s => s with { DriverSettings = new() { ["mountType"] = "Polar" } });
        _h.Slots[1].Connect(1);

        _h.Settings.UpdateSlot(1, s => s with { AxisTravel = new AxisTravelSettings(100, -80, 80) });

        var geometry = _h.Slots[1].Mount.Options.Geometry;
        (geometry.AxisLimitXDegrees, geometry.LowerLimitYDegrees, geometry.UpperLimitYDegrees)
            .ShouldBe((100, -80, 80));
    }

    // ---- A setup page left open ------------------------------------------------------------------------

    [Fact]
    public void Saving_an_old_page_keeps_a_site_and_park_chosen_since()
    {
        var id = _h.Sites.Create(new SiteInput("Garden", 48, 11, 500)).Id;
        var view = new SlotSetupViewModel(
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, _h.Sites);
        // A client writes the site and the mount saves a park position, while the page is open.
        _h.Settings.UpdateSlot(1, s => s with
        {
            Site = SlotSite.LinkedTo(id),
            Park = s.Park with { Name = "Default1", Positions = [new ParkPosition("Default1", new(1, 2))] }
        });

        view.DisplayName = "renamed";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        saved.DisplayName.ShouldBe("renamed");
        saved.Site.ShouldBe(SlotSite.LinkedTo(id));
        saved.Park.Name.ShouldBe("Default1");
    }

    [Fact]
    public void What_the_user_did_change_on_the_page_still_wins()
    {
        var id = _h.Sites.Create(new SiteInput("Garden", 48, 11, 500)).Id;
        var view = new SlotSetupViewModel(
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, _h.Sites);
        _h.Settings.UpdateSlot(1, s => s with { Site = SlotSite.LinkedTo(id) });

        view.Latitude = "10";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Site!.Custom!.LatitudeDeg.ShouldBe(10);
    }
}
