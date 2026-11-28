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
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The bar of coordinates and mount state beside the mount's name, as in GS Point3D Web.</summary>
public sealed class CoordinateBarTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static MountSnapshot Snapshot(
        double ra = 5.5, double dec = -5.25, double lst = 6.75, bool tracking = true,
        SlewState slew = SlewState.None, LinkState link = LinkState.Connected) => new(
        1, 0, 0, new DateTime(2026, 11, 28, 1, 2, 3, DateTimeKind.Utc), default, default, new(ra, dec),
        new(123.5, 45.00001), lst, PierSide.West, tracking, TrackingRate.Sidereal, 0, 0, slew, false, true, true,
        false, link, null);

    private static (string Label, string Value)[] Values(CoordinateBarViewModel view, MountSnapshot? s) =>
        [.. view.Coordinates(s).Select(c => (c.Label, c.Value))];

    [Fact]
    public void Shows_the_six_coordinates_in_their_usual_forms()
    {
        Values(new CoordinateBarViewModel(), Snapshot()).ShouldBe(
        [
            ("Ra", "05h 30:00.00"), ("Dec", "-05° 15:00.00"), ("Az", "123° 30:00.00"),
            ("Alt", "45° 00:00.04"), ("Lha", "01:15:00"), ("Lst", "06h 45:00.00")
        ]);
    }

    [Theory]
    [InlineData(23.0, 1.0, "02:00:00")]
    [InlineData(1.0, 23.0, "-02:00:00")]
    public void The_hour_angle_is_the_short_way_round(double ra, double lst, string expected) =>
        Values(new CoordinateBarViewModel(), Snapshot(ra: ra, lst: lst))[4].Value.ShouldBe(expected);

    // 59.999 seconds must not show as 60.
    [Fact]
    public void Seconds_that_round_up_carry() =>
        Values(new CoordinateBarViewModel(), Snapshot(ra: 5.9999999999))[0].Value.ShouldBe("06h 00:00.00");

    [Fact]
    public void Right_ascension_switches_between_hours_and_degrees()
    {
        var view = new CoordinateBarViewModel();
        view.Coordinates(Snapshot())[0].IsRa.ShouldBeTrue();

        view.ToggleRa();

        view.RaInDegrees.ShouldBeTrue();
        view.Coordinates(Snapshot())[0].Value.ShouldBe("82° 30:00.00");
        view.Coordinates(Snapshot())[5].Value.ShouldBe("06h 45:00.00"); // only right ascension changes
        view.ToggleRa();
        view.Coordinates(Snapshot())[0].Value.ShouldBe("05h 30:00.00");
    }

    [Fact]
    public void The_numbers_do_not_change_with_the_language()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Values(new CoordinateBarViewModel(), Snapshot())[3].Value.ShouldBe("45° 00:00.04");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Without_a_mount_there_are_dashes() =>
        new CoordinateBarViewModel().Coordinates(null).ShouldAllBe(c => c.Value == "--");

    [Theory]
    [InlineData(SlewState.None, false)]
    [InlineData(SlewState.RaDec, true)]
    [InlineData(SlewState.Settling, true)]
    public void The_state_lights_what_is_so(SlewState slew, bool slewing)
    {
        var flags = CoordinateBarViewModel.Flags(Snapshot(slew: slew));

        flags.Select(f => (f.Key, f.On)).ShouldBe(
        [
            ("Tracking", true), ("Slewing", slewing), ("Parked", false), ("AtHome", true), ("Guiding", true)
        ]);
    }

    private async Task<string> Dashboard()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        return WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));
    }

    [Fact]
    public async Task The_bar_stands_beside_the_name_with_the_state_under_the_coordinates()
    {
        _h.Slots[1].Connect(1);

        var page = await Dashboard();

        var head = Regex.Match(page, "<div class=\"dash-head\">(.*?)<div class=\"bar toolbar\">",
            RegexOptions.Singleline).Groups[1].Value;
        head.ShouldContain("<h2");
        var coordinates = head.IndexOf("class=\"cp-rows\"", StringComparison.Ordinal);
        var state = head.IndexOf("class=\"cp-state\"", StringComparison.Ordinal);
        coordinates.ShouldBeGreaterThan(0);
        state.ShouldBeGreaterThan(coordinates);
        head.ShouldContain("Double-click to switch between hours and degrees");
        head.ShouldContain("Live");
        foreach (var word in new[] { "Tracking", "Slewing", "Parked", "At home", "Guiding", "Pier side", "UTC" })
            head.ShouldContain(word);
        Regex.Matches(page, "class=\"cp-state\"").Count.ShouldBe(1);
        // The coordinates are in the bar only.
        Regex.Matches(page, "<dt>Right ascension</dt>").ShouldBeEmpty();
        page.ShouldContain("<dt>Axis 1</dt>");
    }

    [Fact]
    public async Task Without_a_connection_it_says_offline()
    {
        var page = await Dashboard();

        page.ShouldContain("Offline");
        page.ShouldContain("class=\"cp-rows\"");
    }
}
