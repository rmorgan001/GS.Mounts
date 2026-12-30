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
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Saved settings taken up by a connected mount (docs/specs/settings.md).</summary>
public sealed class SettingsLiveTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;

    public SettingsLiveTests() => _lifetime = new(_h.Clock, false, () => false, () => null, () => { });

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ComContext Context => new(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);

    private ITelescopeV4 Telescope()
    {
        ITelescopeV4 telescope = new Telescope1(Context);
        telescope.Connected = true;
        return telescope;
    }

    // A mount takes up a save on the thread that makes it, unless a poll gets to the new options first: it may then
    // apply them a little after Save has returned. So what a save changes is waited for.
    private void Save(Func<SlotSettings, SlotSettings> change) => _h.Settings.UpdateSlot(1, change);

    [Fact]
    public void The_connection_is_locked_while_a_mount_is_connected()
    {
        _h.Slots[1].Connect(1);

        Should.Throw<SettingsException>(() => Save(s => s with { DriverId = null }));
        Should.Throw<SettingsException>(() => Save(s => s with
        {
            Transport = new TransportSettings { Kind = TransportKind.Simulated, Baud = 9600 }
        }));

        _h.Slots[1].Disconnect(1);
        Should.NotThrow(() => Save(s => s with { DriverId = null }));
    }

    [Fact]
    public void A_new_site_applies_to_a_connected_mount()
    {
        var telescope = Telescope();

        Save(s => s with { Site = new ObservingSite(48, 11, 500) });

        SessionHarness.Until(
            () => (telescope.SiteLatitude, telescope.SiteLongitude, telescope.SiteElevation) == (48, 11, 500),
            "the new site");
        var east = telescope.SiderealTime;
        Save(s => s with { Site = new ObservingSite(48, -4, 500) });
        SessionHarness.Until(() => telescope.SiteLongitude == -4, "the new longitude");
        var difference = (east - telescope.SiderealTime + 24) % 24;
        difference.ShouldBe(1, 0.01); // 15 degrees of longitude
    }

    [Fact]
    public void A_new_horizon_limit_applies_to_a_connected_mount()
    {
        var telescope = Telescope();
        telescope.Tracking = true;
        var low = new EquatorialCoordinates(telescope.SiderealTime, -20); // about 18 degrees up from 51.5 north

        Save(s => s with { Limits = new LimitSettings(40, 20, 20) });
        SessionHarness.Until(
            () => _h.Slots[1].Mount.Layer.Options.MinimumAltitudeDegrees == 40, "the new horizon limit");

        Should.Throw<Exception>(() =>
            telescope.SlewToCoordinatesAsync(low.RightAscensionHours, low.DeclinationDegrees));
        telescope.Slewing.ShouldBeFalse();
    }

    // Half an hour short of the meridian with the counterweight down, without a slew: the mount is told it is there.
    private void StandEast(ITelescopeV4 telescope)
    {
        var layer = _h.Slots[1].Mount.Layer;
        layer.ReSyncToPark(new AxisGeometry(layer.Options.Geometry).PrimaryFromHourAngle(-0.5, 40));
        SessionHarness.Until(
            () => Math.Abs(telescope.Declination - 40) < 0.1 && telescope.Tracking, "the new position");
    }

    [Fact]
    public void A_changed_GoTo_side_applies_to_the_next_GoTo_of_a_connected_mount()
    {
        Save(s => s with { Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.Normal } });
        var telescope = Telescope();
        telescope.Tracking = true;
        StandEast(telescope);
        var kept = telescope.SideOfPier;
        // Half an hour past the meridian the normal side is the other one.
        var target = new EquatorialCoordinates((telescope.SiderealTime - 0.5 + 24) % 24, 40);
        telescope.DestinationSideOfPier(target.RightAscensionHours, target.DeclinationDegrees).ShouldNotBe(kept);

        Save(s => s with { Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.KeepCurrent } });

        SessionHarness.Until(
            () => telescope.DestinationSideOfPier(target.RightAscensionHours, target.DeclinationDegrees) == kept,
            "the new GoTo side");
        telescope.SlewToCoordinatesAsync(target.RightAscensionHours, target.DeclinationDegrees);
        SessionHarness.Until(() => !telescope.Slewing, "the slew", 120);
        telescope.RightAscension.ShouldBe(target.RightAscensionHours, 0.01);
        telescope.SideOfPier.ShouldBe(kept);
    }

    [Fact]
    public void A_changed_margin_applies_to_a_connected_mount()
    {
        var telescope = Telescope();
        telescope.Tracking = true;
        // Six minutes of tracking short of the limit, which is 20 degrees west.
        ASCOM.DeviceInterface.PierSide Asked() =>
            telescope.DestinationSideOfPier((telescope.SiderealTime - 18.5 / 15 + 24) % 24, 40);
        StandEast(telescope);
        var kept = telescope.SideOfPier;
        Asked().ShouldNotBe(kept, "the usual ten minutes");

        Save(s => s with { LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 0 } });
        SessionHarness.Until(() => Asked() == kept, "no margin");

        Save(s => s with { LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 30 } });
        SessionHarness.Until(() => Asked() != kept, "a margin of thirty minutes");
    }

    [Fact]
    public void A_changed_move_that_keeps_the_side_reaches_a_connected_mount_with_the_other_two()
    {
        _h.Slots[1].Connect(1);
        var before = _h.Slots[1].Mount;

        Save(s => s with
        {
            Limits = s.Limits! with { GotoSideNearMeridian = GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees = 3 },
            LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 20 }
        });

        _h.Slots[1].Mount.ShouldBeSameAs(before);
        SessionHarness.Until(
            () => before.Layer.Options is
            {
                Geometry: { GotoSideNearMeridian: GotoSide.NormalKeepSmall, KeepSideMaxMoveDegrees: 3 },
                TrackingLimitMarginMinutes: 20
            },
            "the three in the options in use");
    }

    [Fact]
    public void The_settings_are_written_at_connect_and_at_every_change()
    {
        string[] Lines() => [.. _h.Monitor.Records
            .Where(r => r is
            {
                Method: "GotoSideSettings", Device: MonitorDevice.Server, Type: MonitorType.Information
            })
            .Select(r => r.Message)];
        const string atConnect =
            "Option|KeepCurrent|Keep|5.0000|Margin|10.0000|East|20.0000|West|20.0000|TrackingLimit|0.0000|"
            + "LimitsOn|True|Meridian|StopTracking|MeridianPark|Default|"
            + "Latitude|51.5000|Park|Default|ParkSide|pierEast";

        _h.Slots[1].Connect(1);
        Lines().ShouldBe([atConnect]);

        Save(s => s with { LimitActions = s.LimitActions with { TrackingLimitMarginMinutes = 20 } });
        SessionHarness.Until(() => Lines().Length > 1, "the line of the new margin");
        // Not a setting of the side: it has no line, or there would be four below.
        Save(s => s with { DisplayName = "renamed" });
        Save(s => s with
        {
            Park = s.Park with { Positions = [new ParkPosition("Roof", new(10, 130))], Name = "Roof" }
        });
        SessionHarness.Until(() => Lines().Any(line => line.Contains("Roof")), "the line of the new park position");

        var margin = atConnect.Replace("Margin|10", "Margin|20");
        Lines().ShouldBe(
            [atConnect, margin, margin.Replace("Park|Default|ParkSide|pierEast", "Park|Roof|ParkSide|pierWest")]);
    }

    [Fact]
    public void New_poll_intervals_apply_to_a_connected_mount()
    {
        _h.Slots[1].Connect(1);

        Save(s => s with { PollIntervalIdleMs = 400 });

        _h.Slots[1].Mount.State.NextInterval.ShouldBe(TimeSpan.FromMilliseconds(400));
    }

    [Fact]
    public void New_guide_rates_apply_and_an_unrelated_save_leaves_a_clients_own()
    {
        var telescope = Telescope();

        Save(s => s with { GuideRates = new GuideRateSettings(0.001, 0.0015) });
        SessionHarness.Until(
            () => (telescope.GuideRateRightAscension, telescope.GuideRateDeclination) == (0.001, 0.0015),
            "the new guide rates");

        telescope.GuideRateRightAscension = 0.003;
        Save(s => s with { DisplayName = "renamed" });
        telescope.GuideRateRightAscension.ShouldBe(0.003);
    }

    [Fact]
    public void Control_mode_and_raw_commands_apply_at_once()
    {
        var telescope = Telescope();
        var api = new MountApi1(Context);
        api.Connect();
        Should.Throw<Exception>(() => api.SendRaw("tracking|1|0\r", 0, "\r"));

        Save(s => s with { AllowRawCommands = true });
        Should.NotThrow(() => api.SendRaw("tracking|1|0\r", 0, "\r"));

        Save(s => s with { ControlMode = ControlMode.ApiExclusive });
        Should.Throw<Exception>(() => telescope.Tracking = true);
    }

    [Fact]
    public void A_site_saved_during_a_slew_applies_when_it_ends()
    {
        var telescope = Telescope();
        telescope.Tracking = true;
        telescope.SlewToCoordinatesAsync((telescope.SiderealTime + 20) % 24, 30);

        Save(s => s with { Site = new ObservingSite(52, 0, 10) });
        telescope.Slewing.ShouldBeTrue();
        telescope.SiteLatitude.ShouldBe(51.5);

        telescope.AbortSlew();
        SessionHarness.Until(() => telescope.SiteLatitude == 52, "the new site");
    }

    // Crossing the equator turns the mount's angles round; doing that under a connected mount would mislead it.
    [Fact]
    public void A_site_in_the_other_hemisphere_waits_for_the_next_connection()
    {
        var telescope = Telescope();

        Save(s => s with { Site = new ObservingSite(-33, 151, 0) });

        telescope.SiteLatitude.ShouldBe(51.5);
        _h.Monitor.Entries.ShouldContain(e => e.Message.Contains("next connects"));
        telescope.Connected = false;
        telescope.Connected = true;
        telescope.SiteLatitude.ShouldBe(-33);
    }

    [Fact]
    public void Removing_the_site_leaves_a_connected_mount_with_the_one_it_has()
    {
        var telescope = Telescope();

        Save(s => s with { Site = null });

        telescope.SiteLatitude.ShouldBe(51.5);
    }

    [Fact]
    public void The_setup_page_does_not_undo_what_changed_since_it_was_opened()
    {
        var setup = new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers);
        var view = new SlotSetupViewModel(setup, 1);
        Save(s => s with
        {
            Park = s.Park with { AtPark = true, Positions = [new ParkPosition("Roof", new(1, 2))] }
        });

        view.DisplayName = "Bench";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var slot = _h.Settings.GetSlot(1);
        slot.DisplayName.ShouldBe("Bench");
        slot.Park.AtPark.ShouldBeTrue();
        slot.Park.Positions.ShouldHaveSingleItem();
    }

    [Fact]
    public void The_overview_shows_what_is_wrong_with_the_settings_file()
    {
        var folder = Path.Combine(Path.GetTempPath(), "gsm-newer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "schemaVersion": 99 }""");
            var settings = new Infrastructure.Settings.SettingsService(folder);
            var view = new OverviewViewModel(new SlotDirectory(_h.Slots, settings));

            view.Refresh();

            view.Warning.ShouldNotBeNull().ShouldContain("newer version");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
