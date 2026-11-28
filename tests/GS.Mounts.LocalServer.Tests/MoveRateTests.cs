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
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Each mount's ten rates for the direction buttons, set on its setup page.</summary>
public sealed class MoveRateTests : IDisposable
{
    private static readonly double[] Defaults = [0.004, 0.01, 0.03, 0.1, 0.25, 0.5, 1, 2, 3, 4];

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private SlotSetupViewModel Setup() => new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1);

    // ---- The settings ----------------------------------------------------------------------------------

    [Fact]
    public void A_mount_starts_with_ten_rates() => new SlotSettings { Slot = 1 }.MoveRates.ShouldBe(Defaults);

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(20.1)]
    [InlineData(double.NaN)]
    public void A_rate_no_mount_can_move_at_is_refused(double bad)
    {
        double[] rates = [.. Defaults[..9], bad];

        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with { MoveRates = rates }))
            .Message.ShouldBe("Move rates must be above 0 and at most 20 degrees a second");
    }

    [Fact]
    public void There_are_ten_neither_more_nor_less()
    {
        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with { MoveRates = Defaults[..9] }))
            .Message.ShouldBe("Ten move rates are needed");
        Should.Throw<SettingsException>(() => _h.Configure(1, s => s with { MoveRates = [.. Defaults, 5] }));
    }

    [Fact]
    public void They_are_kept_in_the_file()
    {
        double[] rates = [0.002, 0.005, 0.02, 0.05, 0.2, 0.4, 0.8, 1.5, 2.5, 5];
        var folder = Path.Combine(Path.GetTempPath(), "gsm-" + Guid.NewGuid().ToString("N"));
        try
        {
            var settings = new SettingsService(folder, _h.Services.Drivers);
            settings.UpdateSlot(2, s => s with { MoveRates = rates });

            new SettingsService(folder, _h.Services.Drivers).GetSlot(2).MoveRates.ShouldBe(rates);
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    // A file written before there were rates, and one edited by hand into nonsense.
    [Theory]
    [InlineData("")]
    [InlineData(",\"moveRates\":[1,2]")]
    [InlineData(",\"moveRates\":null")]
    public void A_file_without_usable_rates_gets_the_usual_ten(string rates)
    {
        var folder = System.IO.Directory.CreateTempSubdirectory("gsm-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "settings.json"),
                "{\"schemaVersion\":2,\"slots\":[{\"slot\":1,\"displayName\":\"Mine\"" + rates + "}]}");

            var slot = new SettingsService(folder, _h.Services.Drivers).GetSlot(1);

            slot.MoveRates.ShouldBe(Defaults);
            slot.DisplayName.ShouldBe("Mine");
        }
        finally
        {
            System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    // ---- The setup page --------------------------------------------------------------------------------

    [Fact]
    public void Setup_shows_the_ten_and_saves_changes()
    {
        var view = Setup();
        view.MoveRates.Count.ShouldBe(10);
        view.MoveRates[6].ShouldBe("1");

        view.MoveRates[0] = 0.5.ToString(CultureInfo.CurrentCulture);
        view.MoveRates[9] = "6";

        view.Save().ShouldBeTrue(view.ErrorMessage);
        var saved = _h.Settings.GetSlot(1).MoveRates;
        saved[0].ShouldBe(0.5);
        saved[9].ShouldBe(6);
        saved[6].ShouldBe(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("fast")]
    [InlineData("0")]
    public void Setup_refuses_a_box_that_is_not_a_rate(string typed)
    {
        var view = Setup();
        view.MoveRates[3] = typed;

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNullOrEmpty();
        _h.Settings.GetSlot(1).MoveRates.ShouldBe(Defaults);
    }

    [Fact]
    public void Rates_can_be_changed_while_the_mount_is_connected()
    {
        _h.Slots[1].Connect(1);
        var view = Setup();
        view.MoveRates[0] = "3";

        view.Save().ShouldBeTrue(view.ErrorMessage);
    }

    // ---- The dashboard ---------------------------------------------------------------------------------

    [Fact]
    public void The_dashboard_offers_the_mounts_rates_and_follows_a_change()
    {
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.MoveRates.ShouldBe(Defaults);
        view.MoveRate.ShouldBe(1);

        double[] rates = [0.2, 0.4, 0.6, 0.8, 1.2, 1.4, 1.6, 1.8, 2.2, 2.4];
        _h.Configure(1, s => s with { MoveRates = rates });
        view.Refresh();

        view.MoveRates.ShouldBe(rates);
        view.MoveRate.ShouldBe(0.8); // the nearest to the 1 that was chosen
        view.MoveRate = 2.4;
        view.MoveRate.ShouldBe(2.4);
    }

    [Fact]
    public async Task The_pages_show_the_rates()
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

        var move = Regex.Match(dashboard, "<section class=\"move\">.*?<select[^>]*>(.*?)</select>",
            RegexOptions.Singleline).Groups[1].Value;
        Regex.Matches(move, "<option").Count.ShouldBe(10);
        setup.ShouldContain("Move rates (°/s)");
        Regex.Matches(setup, "Rate \\d+ <input").Count.ShouldBe(10);
    }
}
