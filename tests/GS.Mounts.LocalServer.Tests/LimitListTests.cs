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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The flip angles and the lowest altitude are chosen from lists.</summary>
public sealed class LimitListTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public LimitListTests()
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        _h.Configure(1, s => s with { Limits = null });
    }

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetupViewModel View() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    private static string[] Whole(int from, int to) =>
        [.. Enumerable.Range(from, to - from + 1).Select(i => i.ToString(CultureInfo.InvariantCulture))];

    [Fact]
    public void Flip_angles_run_from_0_to_45_and_start_at_15()
    {
        var view = View();

        view.HourAngleEast.ShouldBe("15");
        view.HourAngleWest.ShouldBe("15");
        view.FlipAngleChoices(view.HourAngleEast).ShouldBe(Whole(0, 45));
    }

    [Fact]
    public void A_mount_with_nothing_saved_uses_15()
    {
        _h.Slots[1].Connect(1);

        var geometry = _h.Slots[1].Mount.Options.Geometry;
        geometry.HourAngleLimitEastDegrees.ShouldBe(15);
        geometry.HourAngleLimitWestDegrees.ShouldBe(15);
        _h.Slots[1].Mount.Options.MinimumAltitudeDegrees.ShouldBeNull();
    }

    [Fact]
    public void The_lowest_altitude_runs_from_minus_45_to_45_with_no_limit_possible()
    {
        var view = View();

        view.MinimumAltitude.ShouldBe(""); // no limit
        view.AltitudeChoices.ShouldBe(Whole(-45, 45));
    }

    [Fact]
    public void Lists_left_alone_save_no_limits()
    {
        var view = View();

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Limits.ShouldBeNull();
    }

    [Fact]
    public void Choosing_one_saves_the_others_as_shown()
    {
        var view = View();
        view.MinimumAltitude = "-10";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Limits.ShouldBe(new LimitSettings(-10, 15, 15));
        View().MinimumAltitude.ShouldBe("-10");
    }

    [Fact]
    public void No_altitude_limit_stays_none()
    {
        var view = View();
        view.HourAngleWest = "30";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).Limits.ShouldBe(new LimitSettings(-90, 15, 30));
        View().MinimumAltitude.ShouldBe("");
    }

    [Fact]
    public void Values_between_the_steps_are_in_the_lists()
    {
        _h.Configure(1, s => s with { Limits = new LimitSettings(-2.5, 7.5, 15) });
        var view = View();

        view.AltitudeChoices.Count.ShouldBe(92);
        view.AltitudeChoices[43].ShouldBe("-2.5");
        view.FlipAngleChoices(view.HourAngleEast)[8].ShouldBe("7.5");
    }

    [Theory]
    [InlineData(-46, 15, 15)]
    [InlineData(46, 15, 15)]
    [InlineData(0, 46, 15)]
    [InlineData(0, 15, 46)]
    [InlineData(0, -1, 15)]
    public void Values_outside_the_lists_are_refused(double altitude, double east, double west) =>
        Should.Throw<SettingsException>(() => SettingsValidator.Validate(
            new SlotSettings { Slot = 1, Limits = new LimitSettings(altitude, east, west) }));

    [Theory]
    [InlineData(-90, 0, 45)]
    [InlineData(-45, 45, 0)]
    [InlineData(45, 15, 15)]
    public void The_ends_and_no_limit_are_accepted(double altitude, double east, double west) =>
        Should.NotThrow(() => SettingsValidator.Validate(
            new SlotSettings { Slot = 1, Limits = new LimitSettings(altitude, east, west) }));

    [Fact]
    public async Task The_page_offers_lists()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var lists = Regex.Matches(page, "<select[^>]*>(.*?)</select>", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).ToList();
        lists.Count(l => l.Contains(">0°<") && l.Contains(">45°<") && !l.Contains(">-45°<")).ShouldBe(2);
        lists.Count(l => l.Contains(">-45°<") && l.Contains(">45°<") && l.Contains("No limit")).ShouldBe(1);
    }
}
