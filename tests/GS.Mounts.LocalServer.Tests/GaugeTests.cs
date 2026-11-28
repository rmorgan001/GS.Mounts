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
using System.Net;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The gauges on the mount page's Main tab.</summary>
public sealed class GaugeTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountSnapshot Snapshot()
    {
        _h.Slots[1].Connect(MountPanel.Client);
        return new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory()).Read().Snapshot!;
    }

    private static MountSnapshot At(
        MountSnapshot s, double axis1, double axis2, double azimuth, double altitude, double hourAngle) => s with
    {
        Axis1 = s.Axis1 with { Degrees = axis1 }, Axis2 = s.Axis2 with { Degrees = axis2 },
        AltAz = new HorizontalCoordinates(azimuth, altitude),
        SiderealTimeHours = 12, RaDec = new EquatorialCoordinates(12 - hourAngle, 0)
    };

    private static Gauge Of(IReadOnlyList<Gauge> gauges, string key) => gauges.Single(g => g.Key == key);

    [Theory]
    [InlineData(90, false, 0)]
    [InlineData(0, false, 90)]
    [InlineData(180, false, 270)]
    [InlineData(-30, false, 120)]
    [InlineData(90, true, 180)]
    public void An_axis_dial_has_90_at_the_top_and_runs_anticlockwise(double axis, bool flipped, double needle)
    {
        var gauges = Gauges.Of(At(Snapshot(), axis, axis, 0, 0, 1), AlignmentMode.GermanPolar, 51.5, flipped);

        Of(gauges, "RaAxis").Needle!.Value.ShouldBe(needle, 1e-9);
        // The optics turn only the first axis dial.
        Of(gauges, "DecAxis").Needle!.Value.ShouldBe(((90 - axis) % 360 + 360) % 360, 1e-9);
    }

    [Theory]
    [InlineData(51.5, "West", "East", "North", "South")]
    [InlineData(-33, "East", "West", "South", "North")]
    public void The_axis_dials_are_labelled_for_the_hemisphere(
        double latitude, string raLeft, string raRight, string decLeft, string decRight)
    {
        var gauges = Gauges.Of(null, AlignmentMode.GermanPolar, latitude, false);

        (Of(gauges, "RaAxis").Left, Of(gauges, "RaAxis").Right).ShouldBe((raLeft, raRight));
        (Of(gauges, "DecAxis").Left, Of(gauges, "DecAxis").Right).ShouldBe((decLeft, decRight));
    }

    [Theory]
    [InlineData(-2, 30, 60, "180°", "0°")]
    [InlineData(2, 30, 300, "0°", "180°")]
    [InlineData(2, 90, 0, "0°", "180°")]
    public void The_altitude_is_read_from_the_side_the_mount_looks_to(
        double hourAngle, double altitude, double needle, string left, string right)
    {
        var gauge = Of(Gauges.Of(
            At(Snapshot(), 0, 0, 135, altitude, hourAngle), AlignmentMode.GermanPolar, 51.5, false), "Alt");

        gauge.Needle!.Value.ShouldBe(needle, 1e-9);
        (gauge.Left, gauge.Right, gauge.Value).ShouldBe((left, right, $"{altitude:0.00}°"));
    }

    [Fact]
    public void An_altazimuth_mount_reads_altitude_from_the_right_and_azimuth_as_a_compass()
    {
        var gauges = Gauges.Of(At(Snapshot(), 0, 0, 135, 30, 2), AlignmentMode.AltAz, 51.5, false);

        Of(gauges, "Alt").Needle!.Value.ShouldBe(60, 1e-9);
        (Of(gauges, "Alt").Left, Of(gauges, "Alt").Right).ShouldBe(("", "0°"));
        Of(gauges, "Az").Needle!.Value.ShouldBe(135, 1e-9);
    }

    [Fact]
    public void With_nothing_known_there_are_no_needles() =>
        Gauges.Of(null, AlignmentMode.GermanPolar, 0, false)
            .ShouldAllBe(g => g.Needle == null && g.Value == "--");

    [Fact]
    public async Task The_Main_tab_has_them_and_the_other_tabs_do_not()
    {
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };
        async Task<string> Get(string path) => WebUtility.HtmlDecode(await client.GetStringAsync(path));

        var main = await Get("/mount/1");

        foreach (var words in new[]
                 {
                     "class=\"gauges-card", "Gauges", "Optics", "Mount Ra/Az axis", "Mount Dec/Alt axis",
                     "Azimuth", "Altitude", "90.00°"
                 })
            main.ShouldContain(words);
        System.Text.RegularExpressions.Regex.Matches(main, "class=\"gauges-card").Count.ShouldBe(1);
        (await Get("/mount/1?tab=model")).ShouldNotContain("gauges-card");
    }
}
