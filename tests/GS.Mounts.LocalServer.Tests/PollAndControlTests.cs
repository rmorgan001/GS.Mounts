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

/// <summary>The moving poll interval's list, and who may command a new slot.</summary>
public sealed class PollAndControlTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public PollAndControlTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose()
    {
        CultureInfo.CurrentCulture = _culture;
        _h.Dispose();
    }

    private SlotSetupViewModel View(int slot = 1) =>
        new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), slot);

    private static string[] Tens => [.. Enumerable.Range(0, 21).Select(i => $"{50 + i * 10}")];

    [Fact]
    public void A_new_slot_polls_every_50_ms_when_moving_and_takes_ASCOM_commands_only()
    {
        var slot = new SlotSettings { Slot = 2 };

        slot.PollIntervalActiveMs.ShouldBe(50);
        slot.ControlMode.ShouldBe(ControlMode.AscomOnly);
        View(2).ControlMode.ShouldBe(ControlMode.AscomOnly);
        View(2).ActiveIntervalMs.ShouldBe("50");
    }

    [Fact]
    public void The_moving_interval_runs_from_50_to_250_in_tens()
    {
        _h.Configure(1, s => s with { PollIntervalActiveMs = 50 });

        View().ActiveIntervalChoices.ShouldBe(Tens);
    }

    // The file still takes any interval from 10 to 500, which the six-slot performance check needs.
    [Fact]
    public void A_saved_interval_that_is_not_in_the_list_is_added_to_it()
    {
        var view = View(); // the harness saves 20

        view.ActiveIntervalChoices.Count.ShouldBe(22);
        view.ActiveIntervalChoices[0].ShouldBe("20");
        view.Save().ShouldBeTrue(view.ErrorMessage);
        _h.Settings.GetSlot(1).PollIntervalActiveMs.ShouldBe(20);
    }

    [Fact]
    public async Task The_page_offers_the_list()
    {
        _h.Configure(1, s => s with { PollIntervalActiveMs = 50 });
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
        lists.Count(l => l.Contains(">50 ms<") && l.Contains(">250 ms<") && !l.Contains(">260 ms<")).ShouldBe(1);
    }
}
