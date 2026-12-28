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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What GSServer remembers between runs: the spiral search's figures and the GPS port and speed, and its clock.</summary>
public sealed class RememberedValuesTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private MountDashboardViewModel Dashboard() => new(Directory.Panel(1));

    // ---- The spiral search ---------------------------------------------------------------------------------

    [Fact]
    public void The_spiral_search_starts_as_GSServer_does()
    {
        var spiral = new SlotSettings { Slot = 1 }.Spiral;

        (spiral.WidthArcseconds, spiral.HeightArcseconds, spiral.Limits).ShouldBe((4800, 4800, true));
    }

    [Fact]
    public void Its_figures_are_kept_for_the_mount()
    {
        _h.Configure(1);
        var view = Dashboard();
        (view.SpiralWidthArcseconds, view.SpiralHeightArcseconds, view.SpiralLimits) = (1200, 900, false);

        view.SaveSpiral();

        view.ErrorMessage.ShouldBeNull();
        _h.Settings.GetSlot(1).Spiral.ShouldBe(new SpiralSettings(1200, 900, false));
        var next = Dashboard();
        next.UseSavedSpiral();
        (next.SpiralWidthArcseconds, next.SpiralHeightArcseconds, next.SpiralLimits).ShouldBe((1200, 900, false));
    }

    [Theory]
    [InlineData(0, 4800)]
    [InlineData(4800, 0)]
    [InlineData(1296001, 4800)]
    [InlineData(4800, 1296001)]
    public void A_step_that_cannot_be_used_is_refused(int width, int height)
    {
        SettingsValidator.Check(new SlotSettings { Slot = 1, Spiral = new SpiralSettings(width, height, true) })
            .Any(p => p.Path.StartsWith("spiral")).ShouldBeTrue();
    }

    [Fact]
    public void Nothing_saved_leaves_the_figures_as_they_start()
    {
        _h.Configure(1);
        var view = Dashboard();
        view.SpiralWidthArcseconds = 77;

        view.UseSavedSpiral();

        view.SpiralWidthArcseconds.ShouldBe(4800);
    }

    // ---- The GPS dialog ------------------------------------------------------------------------------------

    private sealed class Receiver : IGpsReader
    {
        public IReadOnlyList<string> Ports() => ["COM3", "COM7"];

        public Task<GpsFix> ReadAsync(GpsRequest request, CancellationToken cancellationToken) => Task.FromResult(Fix);
    }

    private static readonly GpsFix Fix = new(
        "$GPGGA", 29.57074, -98.27017, 227, new DateTime(2026, 11, 28, 1, 5, 37, DateTimeKind.Utc),
        new DateTime(2026, 11, 28, 1, 5, 40, DateTimeKind.Utc));

    private sealed class Clock(DateTime now) : IComputerClock
    {
        public DateTime UtcNow { get; } = now;
        public DateTime? Set { get; private set; }
        public Exception? Fails { get; init; }

        void IComputerClock.Set(DateTime utc)
        {
            if (Fails is not null) throw Fails;
            Set = utc;
        }
    }

    [Fact]
    public void The_usual_port_and_speed_are_GSServer_s_and_the_server_keeps_none()
    {
        var server = new ServerSettings();

        (server.GpsPort, server.GpsBaud, server.GpsTimeout).ShouldBe((null, 4800, 20));
        SettingsValidator.Check(new ServerSettings { GpsTimeout = 4 }).Any(p => p.Path == "gpsTimeout").ShouldBeTrue();
        SettingsValidator.Check(new ServerSettings { GpsTimeout = 121 }).Any(p => p.Path == "gpsTimeout").ShouldBeTrue();
        SettingsValidator.Check(new ServerSettings { GpsTimeout = 5 }).Any(p => p.Path == "gpsTimeout").ShouldBeFalse();
        SettingsValidator.Check(new ServerSettings { GpsTimeout = 120 }).Any(p => p.Path == "gpsTimeout").ShouldBeFalse();
        SettingsValidator.Check(new ServerSettings { GpsBaud = 299 }).Any(p => p.Path == "gpsBaud").ShouldBeTrue();
        SettingsValidator.Check(new ServerSettings { GpsBaud = 115200 }).Any(p => p.Path == "gpsBaud").ShouldBeFalse();
    }

    [Fact]
    public void The_dialog_opens_on_the_port_and_speed_used_last()
    {
        var gps = new GpsViewModel(new Receiver()) { RememberedPort = "COM7", RememberedBaud = 9600, RememberedTimeout = 45 };

        gps.Open();

        (gps.Port, gps.Baud, gps.TimeoutSeconds).ShouldBe(("COM7", 9600, 45));
    }

    [Fact]
    public void A_port_no_longer_there_gives_way_to_the_first()
    {
        var gps = new GpsViewModel(new Receiver()) { RememberedPort = "COM99", RememberedBaud = 9600 };

        gps.Open();

        (gps.Port, gps.Baud).ShouldBe(("COM3", 9600));
    }

    [Fact]
    public async Task Reading_remembers_what_it_read_with()
    {
        (string Port, int Baud, int Seconds)? kept = null;
        var gps = new GpsViewModel(new Receiver()) { Remember = (port, baud, seconds) => kept = (port, baud, seconds) };
        gps.Open();
        (gps.Port, gps.Baud, gps.TimeoutSeconds) = ("COM7", 38400, 30);

        await gps.RetrieveAsync();

        kept.ShouldBe(("COM7", 38400, 30));
    }

    [Fact]
    public void The_server_settings_hold_them()
    {
        var server = _h.Settings.Server;
        _h.Settings.UpdateServer(server with { GpsPort = "COM7", GpsBaud = 9600, GpsTimeout = 45 });

        // As the server finds them when it next starts: read again from the file.
        var read = new SettingsService(Path.GetDirectoryName(_h.SettingsFile)!, [_h.Simulator]).Server;

        (read.GpsPort, read.GpsBaud, read.GpsTimeout).ShouldBe(("COM7", 9600, 45));
    }

    [Fact]
    public async Task The_computer_s_clock_is_set_to_the_GPS_time_carried_forward()
    {
        // The fix was taken at 01:05:40 by the computer, 3 s fast; the computer now says 01:05:50.
        var clock = new Clock(new DateTime(2026, 11, 28, 1, 5, 50, DateTimeKind.Utc));
        var gps = new GpsViewModel(new Receiver(), clock);
        gps.Open();
        await gps.RetrieveAsync();

        gps.SetClock();

        gps.ErrorMessage.ShouldBeNull();
        clock.Set.ShouldBe(new DateTime(2026, 11, 28, 1, 5, 47, DateTimeKind.Utc));
        gps.ClockMessage.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_clock_that_cannot_be_set_says_why()
    {
        var clock = new Clock(DateTime.UtcNow) { Fails = new UnauthorizedAccessException("Needs administrator rights") };
        var gps = new GpsViewModel(new Receiver(), clock);
        gps.Open();
        await gps.RetrieveAsync();

        gps.SetClock();

        gps.ErrorMessage.ShouldNotBeNull().ShouldContain("administrator");
        gps.ClockMessage.ShouldBeNull();
    }

    [Fact]
    public void Without_a_fix_or_a_clock_nothing_is_set()
    {
        var clock = new Clock(DateTime.UtcNow);
        var gps = new GpsViewModel(new Receiver(), clock);
        gps.Open();

        gps.SetClock();

        clock.Set.ShouldBeNull();
        new GpsViewModel(new Receiver()).CanSetClock.ShouldBeFalse();
    }

    // ---- The sites page uses the GPS as a lookup -----------------------------------------------------------

    [Fact]
    public void A_fix_fills_in_the_place_of_a_site_being_added_and_leaves_its_name_and_air()
    {
        var sites = new SitesViewModel(_h.Sites);
        sites.Add();
        sites.Name = "Garden";
        sites.Temperature = "7";

        sites.UsePlace(Fix);

        (sites.Latitude, sites.Longitude, sites.Elevation).ShouldBe(
            (29.57074.ToString("0.######", System.Globalization.CultureInfo.CurrentCulture),
             (-98.27017).ToString("0.######", System.Globalization.CultureInfo.CurrentCulture),
             227.ToString("0.######", System.Globalization.CultureInfo.CurrentCulture)));
        (sites.Name, sites.Temperature).ShouldBe(("Garden", "7"));
    }

    [Fact]
    public void A_fix_without_an_elevation_leaves_the_elevation_alone()
    {
        var sites = new SitesViewModel(_h.Sites);
        sites.Add();
        sites.Elevation = "12";

        sites.UsePlace(Fix with { ElevationM = null });

        sites.Elevation.ShouldBe("12");
    }
}