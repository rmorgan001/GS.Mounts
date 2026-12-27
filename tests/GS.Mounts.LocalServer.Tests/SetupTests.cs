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
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using ASCOM.DeviceInterface;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Setup;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Slot setup and SetupDialog (spec section 13.3).</summary>
public sealed class SetupTests : IDisposable
{
    private readonly SessionHarness _h = new();
    private readonly ConcurrentQueue<(int Slot, Guid Session)> _opened = new();
    private readonly SetupCoordinator _coordinator;

    public SetupTests() => _coordinator = new SetupCoordinator(
        (slot, session) => _opened.Enqueue((slot, session)), TimeSpan.FromMilliseconds(200));

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private Task<SetupResult> Request(int slot, double seconds = 10)
    {
        var request = Task.Factory.StartNew(
            () => _coordinator.RequestSetup(slot, TimeSpan.FromSeconds(seconds)), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        SessionHarness.Until(() => _opened.Any(o => o.Slot == slot) || request.IsCompleted, "the page to open");
        return request;
    }

    private Guid Opened(int slot) => _opened.Last(o => o.Slot == slot).Session;

    // ---- The coordinator -------------------------------------------------------------------------------

    [Theory]
    [InlineData(SetupResult.Saved)]
    [InlineData(SetupResult.Cancelled)]
    public async Task A_request_opens_the_page_and_returns_what_the_user_did(SetupResult result)
    {
        var request = Request(1);
        request.IsCompleted.ShouldBeFalse();

        _coordinator.Complete(1, Opened(1), result).ShouldBeTrue();

        (await request).ShouldBe(result);
        _coordinator.Complete(1, Opened(1), result).ShouldBeFalse();
    }

    [Fact]
    public async Task A_second_caller_joins_the_slots_session()
    {
        var first = Request(1);
        var answer = SetupResult.TimedOut;
        var second = new Thread(() => answer = _coordinator.RequestSetup(1, TimeSpan.FromSeconds(60)));
        second.Start();
        // The second caller is known to be waiting inside the request, however long this computer took to start it:
        // answered after a fixed time, a caller that had not yet asked opened a page of its own and timed out.
        SessionHarness.Until(() => second.ThreadState.HasFlag(ThreadState.WaitSleepJoin), "the second caller to wait");
        _opened.Count.ShouldBe(1);

        _coordinator.Complete(1, Opened(1), SetupResult.Saved);

        (await first).ShouldBe(SetupResult.Saved);
        second.Join(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        answer.ShouldBe(SetupResult.Saved);
        _opened.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Slots_are_independent()
    {
        var one = Request(1);
        var two = Request(2);
        _coordinator.Complete(2, Opened(1), SetupResult.Saved).ShouldBeFalse();

        _coordinator.Complete(2, Opened(2), SetupResult.Cancelled).ShouldBeTrue();

        (await two).ShouldBe(SetupResult.Cancelled);
        one.IsCompleted.ShouldBeFalse();
        _coordinator.Complete(1, Opened(1), SetupResult.Saved);
        await one;
    }

    [Fact]
    public async Task A_request_nobody_answers_times_out_and_the_next_opens_afresh()
    {
        (await Request(1, seconds: 0.2)).ShouldBe(SetupResult.TimedOut);

        var again = Request(1);
        SessionHarness.Until(() => _opened.Count == 2, "a second page");
        _coordinator.Complete(1, Opened(1), SetupResult.Saved);
        (await again).ShouldBe(SetupResult.Saved);
    }

    [Fact]
    public async Task A_page_that_closes_without_answering_ends_the_request()
    {
        var request = Request(1);
        _coordinator.PageOpened(1, Opened(1));

        _coordinator.PageClosed(1, Opened(1));

        (await request).ShouldBe(SetupResult.BrowserClosed);
    }

    [Fact]
    public async Task A_page_that_comes_back_in_time_keeps_the_request_open()
    {
        // The time to come back in is measured by a clock that the test moves, so that a busy computer that sets this
        // thread aside between the closing and the reopening is not taken for a page that stayed away.
        var time = new FakeTimeProvider();
        var grace = TimeSpan.FromSeconds(2);
        var coordinator = new SetupCoordinator((slot, session) => _opened.Enqueue((slot, session)), grace, time);
        var request = Task.Factory.StartNew(
            () => coordinator.RequestSetup(1, TimeSpan.FromSeconds(60)), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        SessionHarness.Until(() => !_opened.IsEmpty, "the page to open");
        coordinator.PageOpened(1, Opened(1));
        coordinator.PageClosed(1, Opened(1));
        coordinator.PageOpened(1, Opened(1)); // a reload

        // The time runs out, and what it does then is done on another thread: it is over when it has been counted.
        time.Advance(grace);
        SessionHarness.Until(() => coordinator.GracesOver == 1, "the time to come back in to run out");

        // Had it ended the request, there would be none left for the page to complete.
        request.IsCompleted.ShouldBeFalse();
        coordinator.Complete(1, Opened(1), SetupResult.Saved).ShouldBeTrue();
        (await request).ShouldBe(SetupResult.Saved);
    }

    // SetupDialog waits, and holds up nobody else.
    [Fact]
    public async Task SetupDialog_blocks_only_its_own_client()
    {
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        var context = new ComContext(lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock) { Setup = _coordinator };
        ITelescopeV4 waiting = new Telescope1(context);
        ITelescopeV4 other = new Telescope1(context);

        var dialog = Task.Factory.StartNew(waiting.SetupDialog, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        SessionHarness.Until(() => !_opened.IsEmpty, "the page");
        other.Connected = true;
        other.AtHome.ShouldBeTrue();
        dialog.IsCompleted.ShouldBeFalse();

        _coordinator.Complete(1, Opened(1), SetupResult.Cancelled);

        await dialog.WaitAsync(TimeSpan.FromSeconds(30));
    }

    // ---- Saving ----------------------------------------------------------------------------------------

    private static string Text(double value) => value.ToString(CultureInfo.CurrentCulture);

    [Fact]
    public void An_unconfigured_slot_can_be_set_up_and_then_connected()
    {
        var view = new SlotSetupViewModel(Setup, 3);
        view.Drivers.Select(d => d.DriverId).ShouldBe(["Simulator"]);

        view.DriverId = "Simulator";
        view.DisplayName = "Bench";
        view.Latitude = Text(-33);
        view.Longitude = Text(150.5);
        view.Elevation = Text(40);
        view.Fields["mountType"] = "Polar";
        view.CanFlags["CanPark"] = false;
        view.Save().ShouldBeTrue();

        view.ErrorMessage.ShouldBeNull();
        var slot = _h.Settings.GetSlot(3);
        slot.DisplayName.ShouldBe("Bench");
        slot.Site!.Custom!.LatitudeDeg.ShouldBe(-33);
        _h.Slots[3].Connect(1);
        _h.Slots[3].Mount.Options.Geometry.Mode.ShouldBe(AlignmentMode.Polar);
        _h.Slots[3].Mount.Options.Capabilities.CanPark.ShouldBeFalse();
    }

    [Fact]
    public void Shows_what_is_saved_and_keeps_what_it_does_not_edit()
    {
        _h.Configure(1, s => s with
        {
            DisplayName = "Bench", PollIntervalActiveMs = 40, SyncLimitDegrees = null, 
            Park = new ParkSettings { AtPark = true, Name = "Roof", Positions = [new ParkPosition("Roof", new(60, 70))] },
            Limits = new LimitSettings(5, 10, 15), GuideRates = new GuideRateSettings(0.001, 0.002),
            ControlMode = ControlMode.AscomOnly, AllowRawCommands = true,
            DriverSettings = new() { ["mountType"] = "AltAz", ["unknown"] = 7 }
        });

        var view = new SlotSetupViewModel(Setup, 1);

        view.DisplayName.ShouldBe("Bench");
        view.ActiveIntervalMs.ShouldBe("40");
        view.SyncLimit.ShouldBe("");
        view.MinimumAltitude.ShouldBe(Text(5));
        view.HourAngleEast.ShouldBe(Text(10));
        view.HourAngleWest.ShouldBe(Text(15));
        view.GuideRateRa.ShouldBe((0.001 / (15.0410671787 / 3600) * 100).ToString("0.####", CultureInfo.CurrentCulture));
        view.ControlMode.ShouldBe(ControlMode.AscomOnly);
        view.ParkNames.ShouldBe(["Roof"]);
        view.ParkName.ShouldBe("Roof");
        view.Fields["mountType"].ShouldBe("AltAz");

        view.Save().ShouldBeTrue();

        var slot = _h.Settings.GetSlot(1);
        slot.Park.AtPark.ShouldBeTrue();
        slot.Park.Positions.Single().Position.ShouldBe(new AxisPosition(60, 70));
        slot.DriverSettings["unknown"]!.GetValue<int>().ShouldBe(7);
        slot.Limits.ShouldBe(new LimitSettings(5, 10, 15));
        slot.SyncLimitDegrees.ShouldBeNull();
    }

    [Fact]
    public void Empty_limits_and_guide_rates_are_saved_as_none()
    {
        var view = new SlotSetupViewModel(Setup, 1);
        view.MinimumAltitude = "";
        view.HourAngleEast = "";
        view.HourAngleWest = "";
        view.GuideRateRa = "";
        view.GuideRateDec = "";

        view.Save().ShouldBeTrue();

        _h.Settings.GetSlot(1).Limits.ShouldBeNull();
        _h.Settings.GetSlot(1).GuideRates.ShouldBeNull();
    }

    [Theory]
    [InlineData("Latitude", "north")]
    [InlineData("Latitude", "91")]
    [InlineData("ActiveIntervalMs", "5")]
    [InlineData("HourAngleEast", "100")]
    [InlineData("Field:latencyMilliseconds", "-1")]
    [InlineData("Field:maximumRate", "fast")]
    public void A_value_that_cannot_be_used_is_reported_and_nothing_is_saved(string name, string value)
    {
        var view = new SlotSetupViewModel(Setup, 1);
        if (name.StartsWith("Field:")) view.Fields[name[6..]] = value;
        else typeof(SlotSetupViewModel).GetProperty(name)!.SetValue(view, value);
        view.DisplayName = "Changed";

        view.Save().ShouldBeFalse();

        view.ErrorMessage.ShouldNotBeNullOrWhiteSpace();
        _h.Settings.GetSlot(1).DisplayName.ShouldBe("");
    }

    [Fact]
    public void The_driver_cannot_be_changed_while_the_slot_is_connected()
    {
        _h.Slots[1].Connect(1);
        var view = new SlotSetupViewModel(Setup, 1);
        view.Connected.ShouldBeTrue();

        view.Fields["mountType"] = "AltAz";
        view.Save().ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Disconnect GS Mount 1");

        view.Load();
        view.DisplayName = "While connected";
        view.Save().ShouldBeTrue();
        _h.Settings.GetSlot(1).DisplayName.ShouldBe("While connected");
    }

    // ---- The page --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_setup_page_is_served_with_a_banner_when_an_application_asked_for_it()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            Setup, _coordinator);
        using var client = new HttpClient { BaseAddress = host.Address };
        var request = Request(1);

        var plain = await client.GetStringAsync("/mount/1/setup");
        var asked = await client.GetStringAsync($"/mount/1/setup?session={Opened(1)}");

        plain.ShouldContain("Latitude");
        plain.ShouldContain("Simulator");
        plain.ShouldNotContain("Opened by an ASCOM application");
        asked.ShouldContain("Opened by an ASCOM application");
        asked.ShouldContain("Cancel");
        _coordinator.Complete(1, Opened(1), SetupResult.Cancelled);
        await request;
    }

    // The page an application's setup call opens has a message on it from its first drawing: see PageTakenDownTests.
    [Fact]
    public async Task A_page_served_with_a_message_on_it_logs_no_error_when_its_answer_has_gone()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            Setup, _coordinator);
        var request = Request(1);

        (await PageTakenDownTests.ReadToItsEnd(host.Address, $"/mount/1/setup?session={Opened(1)}"))
            .ShouldContain("Opened by an ASCOM application");

        _h.Monitor.Entries.Where(e => e.Type == MonitorType.Error).Select(e => e.Message).ShouldBeEmpty();
        _coordinator.Complete(1, Opened(1), SetupResult.Cancelled);
        await request;
    }
}
