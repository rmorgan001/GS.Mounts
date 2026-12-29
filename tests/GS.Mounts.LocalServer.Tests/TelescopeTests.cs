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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using Shouldly;
using AscomInvalidOperation = ASCOM.InvalidOperationException;
using AscomNotConnected = ASCOM.NotConnectedException;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>ITelescopeV4 on a simulated slot (spec section 11.7).</summary>
public sealed class TelescopeTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public TelescopeTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    private ITelescopeV4 Create() => new Telescope1(_context);

    private ITelescopeV4 Connected(Func<SlotSettings, SlotSettings>? settings = null)
    {
        if (settings is not null) _h.Configure(1, settings);
        var telescope = Create();
        telescope.Connected = true;
        return telescope;
    }

    /// <summary>A slot whose simulator is told something.</summary>
    private ITelescopeV4 Simulating(string key, System.Text.Json.Nodes.JsonNode value) =>
        Connected(s => s with { DriverSettings = new() { [key] = value } });

    private static void Wait(Func<bool> condition, string what) => SessionHarness.Until(condition, what, 30);

    /// <summary>Hour angle in hours, west positive, and declination to coordinates.</summary>
    private static (double Ra, double Dec) At(ITelescopeV4 telescope, double hourAngle, double declination) =>
        (Angles.Normalize24(telescope.SiderealTime - hourAngle), declination);

    // The ASCOM collections offer an enumerator without being .NET enumerables.
    private static List<T> Items<T>(System.Collections.IEnumerator enumerator)
    {
        var items = new List<T>();
        while (enumerator.MoveNext()) items.Add((T)enumerator.Current!);
        return items;
    }

    // ASCOM asks DriverVersion for the major and minor numbers only, as "n.n". DriverInfo is free text, and is what
    // a ConformU report sent in for support shows: it gives the release in full.
    [Fact]
    public void The_driver_gives_its_whole_version_in_its_information_and_two_numbers_as_its_version()
    {
        var telescope = Create();
        var whole = typeof(TelescopeComBase).Assembly.GetName().Version!;

        telescope.DriverVersion.ShouldBe($"{whole.Major}.{whole.Minor}");
        telescope.DriverInfo.ShouldBe($"GreenSwamp Mounts {whole.Major}.{whole.Minor}.{whole.Build}, GPL v3");
    }

    // ---- Connection ------------------------------------------------------------------------------------

    [Fact]
    public void Describes_itself_without_being_connected()
    {
        var telescope = Create();

        telescope.InterfaceVersion.ShouldBe((short)4);
        telescope.Name.ShouldBe("GS Mount 1");
        telescope.Description.ShouldContain("GS Mount 1");
        telescope.DriverInfo.ShouldContain("GreenSwamp");
        telescope.DriverVersion.ShouldNotBeNullOrWhiteSpace();
        telescope.SupportedActions.Count.ShouldBe(5);
        telescope.Connected.ShouldBeFalse();
        telescope.Connecting.ShouldBeFalse();
    }

    [Fact]
    public void Everything_else_needs_a_connection()
    {
        var telescope = Create();
        Action[] members =
        [
            () => _ = telescope.RightAscension, () => _ = telescope.Declination, () => _ = telescope.Altitude,
            () => _ = telescope.Azimuth, () => _ = telescope.AtHome, () => _ = telescope.AtPark,
            () => _ = telescope.Slewing, () => _ = telescope.Tracking, () => telescope.Tracking = true,
            () => _ = telescope.SiderealTime, () => _ = telescope.UTCDate, () => _ = telescope.CanSlew,
            () => _ = telescope.AlignmentMode, () => _ = telescope.SideOfPier, () => _ = telescope.DeviceState,
            () => _ = telescope.TrackingRates, () => telescope.CanMoveAxis(TelescopeAxes.axisPrimary),
            () => telescope.AxisRates(TelescopeAxes.axisPrimary), () => telescope.AbortSlew(),
            () => telescope.Park(), () => telescope.MoveAxis(TelescopeAxes.axisPrimary, 1),
            () => telescope.CommandBlind("x", false), () => _ = telescope.SiteLatitude,
            () => telescope.Action("gs.health", "")
        ];

        foreach (var member in members) Should.Throw<AscomNotConnected>(member);
    }

    [Fact]
    public void Connects_and_disconnects_only_itself()
    {
        var first = Connected();
        var second = Create();
        second.Connected.ShouldBeFalse();
        second.Connected = true;

        first.Connected = false;

        first.Connected.ShouldBeFalse();
        second.Connected.ShouldBeTrue();
        second.AtHome.ShouldBeTrue();
        Should.Throw<AscomNotConnected>(() => _ = first.AtHome);
    }

    [Fact]
    public void Connects_asynchronously()
    {
        var telescope = Create();

        telescope.Connect();
        Wait(() => !telescope.Connecting, "the connection");
        telescope.Connected.ShouldBeTrue();

        telescope.Disconnect();
        Wait(() => !telescope.Connecting, "the disconnection");
        telescope.Connected.ShouldBeFalse();
    }

    [Fact]
    public void An_unconfigured_slot_refuses_to_connect()
    {
        var telescope = new Telescope2(_context);

        Should.Throw<AscomNotConnected>(() => ((ITelescopeV4)telescope).Connected = true)
            .Message.ShouldBe("GS Mount 2 is not configured — open Setup");
    }

    // Platform 7: a connection that failed in the background is reported when Connecting is read.
    [Fact]
    public void A_failed_asynchronous_connection_is_reported_once()
    {
        ITelescopeV4 telescope = new Telescope2(_context);
        telescope.Connect();
        Exception? reported = null;

        Wait(() =>
        {
            try
            {
                return !telescope.Connecting && reported is not null;
            }
            catch (Exception e)
            {
                reported = e;
                return false;
            }
        }, "the failure");

        reported.ShouldBeOfType<AscomNotConnected>();
        telescope.Connected.ShouldBeFalse();
        telescope.Connecting.ShouldBeFalse();
    }

    [Fact]
    public void Disposing_disconnects()
    {
        var telescope = Connected();

        ((IDisposable)telescope).Dispose();

        _h.Session().IsOpen.ShouldBeFalse();
        GC.KeepAlive(telescope);
    }

    // ---- Facts about the mount -------------------------------------------------------------------------

    [Fact]
    public void Reports_the_mount_and_site()
    {
        var telescope = Connected(s => s with { Site = new Core.Domain.ObservingSite(-33, 150, 40), EquatorialSystem = Core.Domain.EquatorialSystem.J2000 });

        telescope.AlignmentMode.ShouldBe(AlignmentModes.algGermanPolar);
        telescope.EquatorialSystem.ShouldBe(EquatorialCoordinateType.equJ2000);
        telescope.SiteLatitude.ShouldBe(-33);
        telescope.SiteLongitude.ShouldBe(150);
        telescope.SiteElevation.ShouldBe(40);
        // Windows's clock is read before and after, so that a computer that holds the test up between the readings
        // widens what is allowed rather than failing it.
        var before = DateTime.UtcNow;
        var utc = telescope.UTCDate;
        utc.ShouldBeInRange(before.AddSeconds(-2), DateTime.UtcNow.AddSeconds(2));
        telescope.TrackingRates.Count.ShouldBe(4);
        Items<DriveRates>(telescope.TrackingRates.GetEnumerator()).ShouldBe(
            [DriveRates.driveSidereal, DriveRates.driveLunar, DriveRates.driveSolar, DriveRates.driveKing]);
        telescope.TrackingRates[1].ShouldBe(DriveRates.driveSidereal);
        Should.Throw<InvalidValueException>(() => _ = telescope.TrackingRates[5]);
    }

    [Fact]
    public void Every_capability_follows_the_driver()
    {
        var all = Connected();
        bool[] On(ITelescopeV4 t) =>
        [
            t.CanFindHome, t.CanPark, t.CanUnpark, t.CanSetPark, t.CanPulseGuide, t.CanSetGuideRates,
            t.CanSetTracking, t.CanSetRightAscensionRate, t.CanSetDeclinationRate, t.CanSetPierSide, t.CanSlew,
            t.CanSlewAsync, t.CanSlewAltAz, t.CanSlewAltAzAsync, t.CanSync, t.CanSyncAltAz,
            t.CanMoveAxis(TelescopeAxes.axisPrimary), t.CanMoveAxis(TelescopeAxes.axisSecondary)
        ];
        On(all).ShouldAllBe(can => can);
        all.CanMoveAxis(TelescopeAxes.axisTertiary).ShouldBeFalse();
        all.Connected = false;
        var off = new System.Text.Json.Nodes.JsonObject();
        foreach (var property in typeof(Core.Domain.MountCapabilities).GetProperties()
                     .Where(p => p.PropertyType == typeof(bool)))
            off[char.ToLowerInvariant(property.Name[0]) + property.Name[1..]] = false;

        On(Simulating("capabilities", off)).ShouldAllBe(can => !can);
    }

    // Coordinates are passed through without allowing for refraction, which the client can read.
    [Fact]
    public void Says_it_does_not_correct_for_refraction()
    {
        var telescope = Connected();

        telescope.DoesRefraction.ShouldBeFalse();
        Should.Throw<PropertyNotImplementedException>(() => telescope.DoesRefraction = true);
    }

    [Fact]
    public void Unsupported_members_are_not_implemented()
    {
        var telescope = Connected();

        Should.Throw<PropertyNotImplementedException>(() => _ = telescope.ApertureArea);
        Should.Throw<PropertyNotImplementedException>(() => _ = telescope.ApertureDiameter);
        Should.Throw<PropertyNotImplementedException>(() => _ = telescope.FocalLength);
        Should.Throw<PropertyNotImplementedException>(() => telescope.DoesRefraction = true);
        Should.Throw<PropertyNotImplementedException>(() => telescope.UTCDate = DateTime.UtcNow);
        Should.Throw<MethodNotImplementedException>(() => telescope.CommandBlind("x", false));
        Should.Throw<MethodNotImplementedException>(() => telescope.CommandBool("x", false));
        Should.Throw<MethodNotImplementedException>(() => telescope.CommandString("x", false));
        Should.Throw<MethodNotImplementedException>(() => telescope.SetupDialog());
        Should.Throw<ActionNotImplementedException>(() => telescope.Action("Anything", ""));
    }

    [Fact]
    public void A_switched_off_capability_is_not_implemented()
    {
        var telescope = Simulating("capabilities", new System.Text.Json.Nodes.JsonObject
        {
            ["canPark"] = false, ["canSetTracking"] = false, ["canPulseGuide"] = false, ["canMoveAxis1"] = false
        });

        Should.Throw<MethodNotImplementedException>(() => telescope.Park());
        Should.Throw<PropertyNotImplementedException>(() => telescope.Tracking = true);
        Should.Throw<PropertyNotImplementedException>(() => _ = telescope.IsPulseGuiding);
        Should.Throw<MethodNotImplementedException>(() => telescope.PulseGuide(GuideDirections.guideNorth, 1));
        Should.Throw<MethodNotImplementedException>(() => telescope.MoveAxis(TelescopeAxes.axisPrimary, 1));
        telescope.AxisRates(TelescopeAxes.axisPrimary).Count.ShouldBe(0);
    }

    // ---- Motion ----------------------------------------------------------------------------------------

    [Fact]
    public void Slews_asynchronously_to_coordinates()
    {
        var telescope = Connected();
        telescope.Tracking = true;
        var (ra, dec) = At(telescope, 6, 86);

        telescope.SlewToCoordinatesAsync(ra, dec);

        telescope.Slewing.ShouldBeTrue();
        telescope.TargetRightAscension.ShouldBe(ra);
        Wait(() => !telescope.Slewing, "the slew");
        telescope.Tracking.ShouldBeTrue();
        telescope.RightAscension.ShouldBe(ra, 0.001);
        telescope.Declination.ShouldBe(dec, 0.005);
        telescope.AtHome.ShouldBeFalse();
    }

    [Fact]
    public void Slews_and_syncs_to_the_target()
    {
        var telescope = Connected();
        Should.Throw<ValueNotSetException>(() => _ = telescope.TargetRightAscension);
        Should.Throw<ValueNotSetException>(() => _ = telescope.TargetDeclination);
        telescope.Tracking = true;
        (telescope.TargetRightAscension, telescope.TargetDeclination) = At(telescope, 6, 87);

        telescope.SlewToTarget();

        telescope.Declination.ShouldBe(87, 0.005);
        telescope.TargetDeclination = 86;
        telescope.SyncToTarget();
        telescope.Declination.ShouldBe(86, 0.005);
    }

    [Fact]
    public void Values_out_of_range_are_invalid()
    {
        var telescope = Connected();
        telescope.Tracking = true;

        Should.Throw<InvalidValueException>(() => telescope.SlewToCoordinatesAsync(25, 0));
        Should.Throw<InvalidValueException>(() => telescope.TargetDeclination = 91);
        Should.Throw<InvalidValueException>(() => telescope.MoveAxis(TelescopeAxes.axisPrimary, 100));
        Should.Throw<InvalidValueException>(() => telescope.PulseGuide(GuideDirections.guideNorth, -1));
        Should.Throw<InvalidValueException>(() => telescope.TrackingRate = (DriveRates)9);
        Should.Throw<InvalidValueException>(() => telescope.SlewSettleTime = -1);
        Should.Throw<InvalidValueException>(() => telescope.CanMoveAxis((TelescopeAxes)9));
        Should.Throw<InvalidValueException>(() => telescope.DestinationSideOfPier(-1, 0));
        // Below the slot's horizon limit.
        _h.Session().Disconnect(((TelescopeComBase)telescope).InstanceId);
        var limited = Connected(s => s with { Limits = new LimitSettings(0, 20, 20) });
        limited.Tracking = true;
        var (ra, dec) = At(limited, 1, -60);
        Should.Throw<InvalidValueException>(() => limited.SlewToCoordinatesAsync(ra, dec));
    }

    [Fact]
    public void Calls_in_the_wrong_state_are_invalid_operations()
    {
        var telescope = Connected();

        Should.Throw<AscomInvalidOperation>(() => telescope.SlewToCoordinatesAsync(1, 20)); // not tracking
        Should.Throw<AscomInvalidOperation>(() => telescope.PulseGuide(GuideDirections.guideNorth, 100));
        telescope.TrackingRate = DriveRates.driveLunar;
        Should.Throw<AscomInvalidOperation>(() => telescope.RightAscensionRate = 0.1);
    }

    [Fact]
    public void A_parked_mount_raises_the_parked_exception()
    {
        var telescope = Connected();
        telescope.Park();
        Wait(() => !telescope.Slewing, "the park");
        telescope.AtPark.ShouldBeTrue();

        Should.Throw<ParkedException>(() => telescope.MoveAxis(TelescopeAxes.axisPrimary, 1));
        Should.Throw<ParkedException>(() => telescope.Tracking = true);
        Should.Throw<ParkedException>(() => telescope.AbortSlew());
        telescope.Park(); // returns at once
        telescope.Slewing.ShouldBeFalse();

        telescope.Unpark();
        telescope.AtPark.ShouldBeFalse();
        telescope.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void Move_axis_slews_until_zero_within_its_rates()
    {
        var telescope = Connected();
        var rates = telescope.AxisRates(TelescopeAxes.axisSecondary);
        rates.Count.ShouldBe(1);
        rates[1].Minimum.ShouldBe(0);
        rates[1].Maximum.ShouldBe(4);
        Items<IRate>(rates.GetEnumerator()).Single().Maximum.ShouldBe(4);
        Should.Throw<InvalidValueException>(() => _ = rates[2]);

        telescope.MoveAxis(TelescopeAxes.axisSecondary, -1);
        telescope.Slewing.ShouldBeTrue();
        telescope.MoveAxis(TelescopeAxes.axisSecondary, 0);
        telescope.Slewing.ShouldBeFalse();
    }

    [Fact]
    public void Finds_home_asynchronously()
    {
        var telescope = Connected();
        telescope.MoveAxis(TelescopeAxes.axisSecondary, -2);
        // At least so long: longer only moves the axis further from home.
        Thread.Sleep(500);
        telescope.MoveAxis(TelescopeAxes.axisSecondary, 0);
        telescope.AtHome.ShouldBeFalse();

        telescope.FindHome();

        Wait(() => !telescope.Slewing, "home");
        telescope.AtHome.ShouldBeTrue();
    }

    [Fact]
    public void Abort_ends_a_slew()
    {
        var telescope = Connected();
        telescope.SlewToAltAzAsync(150, 40);
        telescope.Slewing.ShouldBeTrue();

        telescope.AbortSlew();

        Wait(() => !telescope.Slewing, "the abort");
    }

    [Fact] // ASCOM: AbortSlew only begins the stop, and Slewing reads true until the mount is at rest
    [Trait("Category", "Slow")]
    public void Abort_returns_while_the_axes_are_still_braking()
    {
        var telescope = Simulating("acceleration", 0.5);
        // The mount brakes in real time. A computer that kept this thread waiting through all of it, between the abort
        // coming back and the reading after it, would show a mount at rest: so there are three goes, and one that
        // shows the mount still braking is enough.
        var braking = false;
        for (var go = 0; go < 3 && !braking; go++)
        {
            telescope.SlewToAltAzAsync(150, 40);
            Thread.Sleep(3000); // at least that long: up to about 1.5 degrees a second, which takes 3 seconds to lose

            telescope.AbortSlew();

            braking = telescope.Slewing;
            Wait(() => !telescope.Slewing, "the abort");
        }
        braking.ShouldBeTrue();
    }

    [Fact]
    public void Guides_with_a_pulse()
    {
        var telescope = Connected();
        telescope.Tracking = true;
        telescope.GuideRateDeclination = 0.002;
        telescope.GuideRateDeclination.ShouldBe(0.002);

        // The pulse is half a second long and is asked about at once. A computer that holds the test up for longer
        // than that between the two finds it already over, so there are several goes.
        var seenGuiding = false;
        for (var go = 0; go < 10 && !seenGuiding; go++)
        {
            telescope.PulseGuide(GuideDirections.guideNorth, 500);
            seenGuiding = telescope.IsPulseGuiding;
            Wait(() => !telescope.IsPulseGuiding, "the pulse");
        }

        seenGuiding.ShouldBeTrue();
    }

    [Fact]
    public void Tracking_and_its_rates_read_back()
    {
        var telescope = Connected();

        telescope.Tracking = true;
        telescope.RightAscensionRate = 0.1;
        telescope.DeclinationRate = 0.5;

        telescope.Tracking.ShouldBeTrue();
        telescope.RightAscensionRate.ShouldBe(0.1);
        telescope.DeclinationRate.ShouldBe(0.5);
        telescope.TrackingRate = DriveRates.driveSolar;
        telescope.TrackingRate.ShouldBe(DriveRates.driveSolar);
    }

    [Fact]
    public void The_settle_time_is_added_to_a_slew()
    {
        var telescope = Connected();
        telescope.SlewSettleTime.ShouldBe((short)0);
        telescope.SlewSettleTime = 2;
        telescope.Tracking = true;
        var (ra, dec) = At(telescope, 6, 89);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        telescope.SlewToCoordinates(ra, dec);

        watch.Elapsed.TotalSeconds.ShouldBeGreaterThan(2);
        telescope.SlewSettleTime.ShouldBe((short)2);
    }

    [Fact]
    public void Destination_side_of_pier_and_side_of_pier_agree_after_a_slew()
    {
        var telescope = Connected();
        telescope.Tracking = true;
        var (ra, dec) = At(telescope, -5.8, 86);
        var expected = telescope.DestinationSideOfPier(ra, dec);

        telescope.SlewToCoordinates(ra, dec);

        telescope.SideOfPier.ShouldBe(expected);
    }

    // The failure of an asynchronous slew reaches the client when it asks whether the mount is still slewing.
    [Fact]
    public void A_failed_slew_is_reported_by_slewing()
    {
        var telescope = Connected();
        // The silence begins during the slew and the planner gives up.
        telescope.Tracking = true;
        var (ra, dec) = At(telescope, 4, 60);
        telescope.SlewToCoordinatesAsync(ra, dec);
        // The mount refuses everything until the slew is known to have failed, however long that takes on this
        // computer: a silence of a fixed half second could end before a slow one had given the slew up.
        var faults = _h.Simulator.Faults(1);
        faults.ErrorPercent = 100;
        Wait(() => _h.Session().Mount.Layer.LastError is not null, "the slew to fail");
        faults.ErrorPercent = 0;

        Should.Throw<DriverException>(() => Wait(() => !telescope.Slewing, "the failure"));
    }

    [Fact]
    public void Under_API_control_motion_is_refused_but_reads_and_abort_work()
    {
        var telescope = Connected(s => s with { ControlMode = ControlMode.ApiExclusive });

        Should.Throw<AscomInvalidOperation>(() => telescope.Tracking = true).Message.ShouldContain("API control");
        Should.Throw<AscomInvalidOperation>(() => telescope.Park());
        Should.Throw<AscomInvalidOperation>(() => telescope.MoveAxis(TelescopeAxes.axisPrimary, 1));
        telescope.AtHome.ShouldBeTrue();
        telescope.AbortSlew();
    }

    // ---- State and logging -----------------------------------------------------------------------------

    [Fact]
    public void Device_state_lists_the_operational_properties()
    {
        var telescope = Connected();

        var state = Items<IStateValue>(telescope.DeviceState.GetEnumerator()).ToDictionary(v => v.Name, v => v.Value);

        state.Keys.ShouldBe(
        [
            "Altitude", "AtHome", "AtPark", "Azimuth", "Declination", "IsPulseGuiding", "RightAscension",
            "SideOfPier", "SiderealTime", "Slewing", "Tracking", "UTCDate", "TimeStamp"
        ], ignoreOrder: true);
        state["AtHome"].ShouldBe(true);
    }

    [Theory]
    [InlineData(Core.Domain.EquatorialSystem.J2000)]
    [InlineData(Core.Domain.EquatorialSystem.Topocentric)]
    public void Device_state_gives_right_ascension_and_declination_in_the_epoch_the_properties_use(
        Core.Domain.EquatorialSystem system)
    {
        _h.Configure(1, s => s with { Site = new Core.Domain.ObservingSite(-33, 150, 40), EquatorialSystem = system });
        // The harness's transform leaves the sky where it is, so that J2000 and topocentric are the same numbers:
        // this mount's moves it.
        using var slots = new SlotManager(_h.Services with { Celestial = new SkyMoved() });
        var telescope = new Telescope1(new ComContext(_lifetime, slots, _h.Monitor, _h.Settings, _h.Clock));
        telescope.Connected = true;

        // The mount stands still, so its right ascension goes on with the sidereal time: the state's is looked for
        // between a reading made before it and one made after, however long apart this computer makes them. A new
        // sample reports the moment it was measured, a little before the one a position carried forward was worked
        // out for, so a reading may step back by that much: 0.01 h is far more than that, and far less than the hour
        // between the epochs.
        var before = telescope.RightAscension;
        var state = Items<IStateValue>(telescope.DeviceState.GetEnumerator()).ToDictionary(v => v.Name, v => v.Value);
        var after = telescope.RightAscension;

        var ra = (double)state["RightAscension"]!;
        Angles.Normalize12(ra - before).ShouldBeGreaterThan(-0.01);
        Angles.Normalize12(after - ra).ShouldBeGreaterThan(-0.01);
        // At home the mount points at the pole, which the moved sky puts five degrees off in J2000.
        var declination = (double)state["Declination"]!;
        declination.ShouldBe(system == Core.Domain.EquatorialSystem.J2000 ? -85 : -90, 0.001);
        telescope.Declination.ShouldBe(declination, 0.001);
        telescope.EquatorialSystem.ShouldBe(system == Core.Domain.EquatorialSystem.J2000
            ? EquatorialCoordinateType.equJ2000 : EquatorialCoordinateType.equTopocentric);
    }

    /// <summary>A transform that moves the sky: the two epochs are an hour and five degrees apart.</summary>
    private sealed class SkyMoved : ICelestialTransform
    {
        public Core.Domain.EquatorialCoordinates J2000ToTopocentric(
            Core.Domain.EquatorialCoordinates j2000, Core.Domain.ObservingSite site, DateTime utc,
            bool refraction = false) =>
            new(Angles.Normalize24(j2000.RightAscensionHours - 1), j2000.DeclinationDegrees - 5);

        public Core.Domain.EquatorialCoordinates TopocentricToJ2000(
            Core.Domain.EquatorialCoordinates topocentric, Core.Domain.ObservingSite site, DateTime utc,
            bool refraction = false) =>
            new(Angles.Normalize24(topocentric.RightAscensionHours + 1), topocentric.DeclinationDegrees + 5);
    }

    private (MonitorType Type, string Method, string Message)[] DriverRecords() =>
    [
        .. _h.Monitor.Records
            .Where(r => r is { Device: MonitorDevice.Telescope, Category: MonitorCategory.Driver })
            .Select(r => (r.Type, r.Method, r.Message))
    ];

    [Fact]
    public void Calls_are_logged_as_GSServer_logs_them()
    {
        var telescope = Connected();
        var id = ((TelescopeComBase)telescope).InstanceId;

        _ = telescope.AtHome;
        _ = telescope.IsPulseGuiding;
        _ = telescope.DeviceState;
        telescope.Tracking = true;
        telescope.TargetRightAscension = 1.5;
        telescope.PulseGuide(GuideDirections.guideEast, 20);

        var records = DriverRecords();
        records.ShouldContain((MonitorType.Information, "set_Connected", $"True|{id}"));
        records.ShouldContain((MonitorType.Data, "get_AtHome", "True"));
        records.ShouldContain((MonitorType.Data, "get_IsPulseGuiding", "False"));
        records.ShouldContain((MonitorType.Information, "set_Tracking", "True"));
        records.ShouldContain((MonitorType.Information, "set_TargetRightAscension", "01h 30:00.00"));
        records.ShouldContain((MonitorType.Information, "PulseGuide", "guideEast,20"));
        var state = records.Single(r => r.Method == "get_DeviceState");
        state.Type.ShouldBe(MonitorType.Information);
        state.Message.ShouldStartWith("Altitude-");
        state.Message.ShouldContain("|IsPulseGuiding-False|RightAscension-");
        state.Message.ShouldEndWith("|");
    }

    [Fact]
    public void Refused_calls_are_logged_under_GSServer_s_checks()
    {
        var telescope = Connected();
        var id = ((TelescopeComBase)telescope).InstanceId;

        Should.Throw<InvalidValueException>(() => telescope.SlewToCoordinatesAsync(25, 0));
        Should.Throw<ASCOM.InvalidOperationException>(() => telescope.PulseGuide(GuideDirections.guideEast, 20));
        telescope.Connected = false;
        Should.Throw<NotConnectedException>(() => _ = telescope.RightAscension);

        var records = DriverRecords();
        records.ShouldContain(
            (MonitorType.Warning, "CheckRange", "25|0|24|SlewToCoordinatesAsync|RightAscension"));
        records.ShouldContain(r => r.Type == MonitorType.Warning && r.Method == "PulseGuide"
                                   && r.Message.Contains("tracking"));
        records.ShouldContain((MonitorType.Warning, "CheckConnected", $"RightAscension|{id}|Not connected"));
        // As GSServer, a pulse refused for the mount's state is not logged as a command.
        records.ShouldNotContain(r => r.Type == MonitorType.Information && r.Method == "PulseGuide");
    }

    [Fact]
    public void A_value_out_of_range_is_logged_with_its_range()
    {
        var telescope = Connected();

        Should.Throw<InvalidValueException>(() => telescope.SiteLatitude = 91);
        Should.Throw<InvalidValueException>(() => telescope.TargetDeclination = -91);
        Should.Throw<InvalidValueException>(() => telescope.SlewToAltAzAsync(400, 10));

        var checks = DriverRecords().Where(r => r.Method == "CheckRange").Select(r => r.Message).ToArray();
        checks.ShouldBe(
        [
            "91|-90|90|SiteLatitude", "-91|-90|90|TargetDeclination", "400|0|360|SlewToAltAzAsync|azimuth"
        ]);
    }

    [Fact]
    public void A_coordinate_is_logged_for_the_client_and_as_the_mount_holds_it()
    {
        var telescope = Connected();

        _ = telescope.RightAscension;
        _ = telescope.Declination;

        var records = DriverRecords();
        foreach (var member in new[] { "get_RightAscension", "get_Declination" })
            records.Where(r => r.Method == member).Select(r => r.Message.Split('|')[0])
                .ShouldBe(["XForm", "Internal"]);
    }

    [Fact]
    public void A_connection_logs_the_alignment_mode_by_ASCOM_s_name()
    {
        _ = Connected();

        _h.Monitor.Records.ShouldContain(r => r.Method == "set_AlignmentMode" && r.Message == "algGermanPolar");
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_slew_and_a_park_say_which_axis_angles_they_make_for()
    {
        var telescope = Connected();
        telescope.Tracking = true;
        var (ra, dec) = At(telescope, 2, 30);

        telescope.SlewToCoordinatesAsync(ra, dec);
        Wait(() => !telescope.Slewing, "the slew");
        telescope.Park();
        Wait(() => !telescope.Slewing, "the park");

        var slews = _h.Monitor.Records.Where(r => r.Method == "SlewMount").Select(r => r.Message.Split('|'))
            .ToArray();
        slews.Select(s => s[^1]).ShouldBe(["SlewRaDec", "SlewPark"]);
        // from|a|b|to|c|d|SlewType|x
        slews.ShouldAllBe(s => s.Length == 8 && s[3] == "to" && s[4].Length > 0 && s[5].Length > 0);
        (double.Parse(slews[1][4], System.Globalization.CultureInfo.InvariantCulture),
            double.Parse(slews[1][5], System.Globalization.CultureInfo.InvariantCulture)).ShouldBe((90, 90));
    }

    [Fact]
    public void A_pulse_is_logged_from_command_to_end_in_GSServer_s_entries()
    {
        var telescope = Connected();
        telescope.Tracking = true;

        telescope.PulseGuide(GuideDirections.guideWest, 50);
        SessionHarness.Until(() => _h.Monitor.Records.Any(r => r.Method == "AxisPulse_Exit"), "the pulse's end");

        var order = _h.Monitor.Records.Select(r => r.Method)
            .Where(m => m is "PulseGuide" or "AxisPulse_Enter" or "AxisPulse_Exit").ToArray();
        // The driver's command, the server's, then the axis.
        order.ShouldBe(["PulseGuide", "PulseGuide", "AxisPulse_Enter", "AxisPulse_Exit"]);
        _h.Monitor.Records.ShouldContain(r => r.Device == MonitorDevice.Server
            && r.Category == MonitorCategory.Mount && r.Method == "PulseGuide" && r.Message == "guideWest|50");
        var enter = _h.Monitor.Records.Single(r => r.Method == "AxisPulse_Enter").Message.Split('|');
        (enter[0], enter[2]).ShouldBe(("Axis1", "50"));
        var exit = _h.Monitor.Records.Single(r => r.Method == "AxisPulse_Exit").Message.Split('|');
        exit[1..].ShouldBe(enter);
        GC.KeepAlive(telescope);
    }
}
