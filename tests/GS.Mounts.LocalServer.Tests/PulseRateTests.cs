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
using System.Net.Sockets;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Astronomy;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The Move card's guide pulses have ten rates of their own, apart from the mount's guide rate.</summary>
public sealed class PulseRateTests : IDisposable
{
    private static readonly double[] Defaults = [10, 20, 30, 40, 50, 60, 70, 80, 90, 100];

    private static readonly double Sidereal = TrackingRates.ArcsecondsPerSecond(TrackingRate.Sidereal) / 3600;

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    private MountDashboardViewModel Tracking()
    {
        _h.Configure(1);
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.ConnectCommand.Execute(null);
        view.ToggleTrackingCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return view;
    }

    private double PulsedAt(MountDashboardViewModel view)
    {
        view.Pulse(GuideDirection.North, 100);
        view.ErrorMessage.ShouldBeNull();
        SessionHarness.Until(() => !_h.Monitor.Pulses.IsEmpty, "the pulse to be recorded");
        return Math.Abs(_h.Monitor.Pulses.Last().RateDegreesPerSecond);
    }

    [Fact]
    public void A_mount_starts_with_ten_pulse_rates() =>
        new SlotSettings { Slot = 1 }.PulseRates.ShouldBe(Defaults);

    [Theory]
    [InlineData(0)]
    [InlineData(100.1)]
    [InlineData(double.NaN)]
    public void A_rate_outside_the_sidereal_rate_is_refused(double bad)
    {
        double[] rates = [.. Defaults[..9], bad];

        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with { PulseRates = rates }))
            .Message.ShouldBe("Pulse rates must be above 0 and at most 100 % of the sidereal rate");
    }

    [Fact]
    public void There_are_ten() =>
        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with { PulseRates = Defaults[..9] }))
            .Message.ShouldBe("Ten pulse rates are needed");

    [Fact]
    public void Setup_shows_the_ten_and_saves_changes()
    {
        var view = Setup();
        view.PulseRates.Count.ShouldBe(10);
        view.PulseRates[4].ShouldBe("50");

        view.PulseRates[0] = "5";

        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).PulseRates[0].ShouldBe(5);
        _h.Settings.GetSlot(1).MoveRates.ShouldBe(SlotSettings.DefaultMoveRates);
    }

    [Fact]
    public void Unless_one_is_chosen_a_pulse_goes_at_the_mounts_guide_rate()
    {
        var view = Tracking();

        view.PulseRate.ShouldBe(0);
        PulsedAt(view).ShouldBe(Sidereal / 2, 1e-9);
    }

    [Fact]
    public void A_chosen_rate_is_used_for_the_pulse_and_leaves_the_guide_rate_alone()
    {
        var view = Tracking();
        view.PulseRate = 90;

        PulsedAt(view).ShouldBe(Sidereal * 0.9, 1e-9);

        // What ASCOM clients guide at.
        _h.Slots[1].Mount.Layer.GuideRateDeclination.ShouldBe(Sidereal / 2, 1e-9);
    }

    [Fact]
    public void The_choice_follows_a_change_of_the_list()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.PulseRate = 90;

        _h.Configure(1, s => s with { PulseRates = [1, 2, 3, 4, 5, 6, 7, 8, 9, 85] });
        view.Refresh();

        view.PulseRates[^1].ShouldBe(85);
        view.PulseRate.ShouldBe(85);
        view.PulseRate = 0;
        view.PulseRate.ShouldBe(0);
    }

    [Fact]
    public async Task The_move_card_has_a_list_for_pulses()
    {
        _h.Configure(1);
        _h.Slots[1].Connect(1);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers));
        using var client = new HttpClient { BaseAddress = host.Address };

        var dashboard = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1"));
        var setup = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var list = Regex.Match(dashboard, "<select[^>]*class=\"pulse-rate\"[^>]*>(.*?)</select>",
            RegexOptions.Singleline).Groups[1].Value;
        Regex.Matches(list, "<option").Count.ShouldBe(11);
        list.ShouldContain("Mount setting");
        list.ShouldContain("100 %");
        setup.ShouldContain("Pulse rates (% of sidereal)");
        Regex.Matches(setup, "Pulse \\d+ <input").Count.ShouldBe(10);
    }
}
