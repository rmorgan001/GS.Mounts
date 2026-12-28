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
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Timing;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The move rates, pulse rates and driver settings dialogs each go back to their defaults.</summary>
public sealed class ResetToDefaultsTests : IDisposable
{
    private readonly SessionHarness _h = new(new DriverWithADialog());

    public ResetToDefaultsTests() => _h.Configure(1, s => s with
    {
        MoveRates = [.. Enumerable.Repeat(0.5, SlotSettings.MoveRateCount)],
        GuidePulses = [.. Enumerable.Repeat(new GuidePulse(0.5, 250, 300), SlotSettings.MoveRateCount)],
        DriverSettings = new JsonObject { ["maximumRate"] = 9, ["unlisted"] = 1 }
    });

    public void Dispose() => _h.Dispose();

    private SlotSetup Setup => new(_h.Slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel View() => new(Setup, 1);

    private SlotSettings Saved => _h.Settings.GetSlot(1);

    [Fact]
    public void Move_rates_go_back_to_the_usual_ones_once_saved()
    {
        var view = View();
        var pulses = view.PulseRows[0].Duration;

        view.ResetPart(SetupPart.MoveRates);

        Saved.MoveRates[0].ShouldBe(0.5); // nothing is saved yet
        view.PulseRows[0].Duration.ShouldBe(pulses);
        view.Save().ShouldBeTrue(view.ErrorMessage);
        Saved.MoveRates.ShouldBe(SlotSettings.DefaultMoveRates);
        Saved.GuidePulses[0].DurationMs.ShouldBe(250);
    }

    [Fact]
    public void Pulse_rates_go_back_to_the_usual_ones()
    {
        var view = View();

        view.ResetPart(SetupPart.PulseRates);

        view.Save().ShouldBeTrue(view.ErrorMessage);
        Saved.GuidePulses.ShouldBe(SlotSettings.DefaultGuidePulses);
        Saved.MoveRates[0].ShouldBe(0.5);
    }

    // Neither of the server's drivers has a setting for a dialog of its own now, so the tests bring one that does:
    // without it the dialog's reset would have nothing to change.
    private void ChooseTheDriverWithADialog() => _h.Settings.UpdateSlot(1, s => s with
    {
        DriverId = DriverWithADialog.Id,
        DriverSettings = new JsonObject { [DriverWithADialog.Field] = 9, ["maximumRate"] = 9, ["unlisted"] = 1 }
    });

    [Fact]
    public void Driver_settings_go_back_to_the_driver_s_defaults_keeping_what_it_does_not_list()
    {
        ChooseTheDriverWithADialog();
        var view = View();
        view.DialogFields.Select(f => f.Key).ShouldBe([DriverWithADialog.Field]);
        view.Fields[DriverWithADialog.Field].ShouldBe("9");

        view.ResetPart(SetupPart.Driver);

        view.Fields[DriverWithADialog.Field].ShouldBe("4");
        // The advanced settings are on the page, with a button of their own.
        view.Fields["maximumRate"].ShouldBe("9");
        view.Save().ShouldBeTrue(view.ErrorMessage);
        ((int)Saved.DriverSettings[DriverWithADialog.Field]!).ShouldBe(4);
        ((int)Saved.DriverSettings["unlisted"]!).ShouldBe(1);
    }

    [Theory]
    [InlineData(SetupPart.MoveRates)]
    [InlineData(SetupPart.PulseRates)]
    [InlineData(SetupPart.Driver)]
    public void Cancel_undoes_a_reset(SetupPart part)
    {
        ChooseTheDriverWithADialog();
        var view = View();
        (string, string, string, string, string) Boxes() => (view.MoveRates[0], view.PulseRows[0].Rate,
            view.PulseRows[0].Duration, view.Fields[DriverWithADialog.Field], view.Fields["maximumRate"]);
        var before = Boxes();
        var undo = view.Remember(part);

        view.ResetPart(part);
        Boxes().ShouldNotBe(before); // there is something to undo
        undo();

        Boxes().ShouldBe(before);
    }

    // A box that cannot be typed in is not changed behind the person's back.
    [Fact]
    public void What_is_locked_while_connected_stays()
    {
        _h.Slots[1].Connect(1);
        var view = View();
        view.DriverFields.Single(f => f.Key == "maximumRate").LockedWhileConnected.ShouldBeTrue();

        view.ResetAdvanced();

        view.Fields["maximumRate"].ShouldBe("9");
    }

    [Fact]
    public async Task The_driver_dialog_the_health_thresholds_and_the_advanced_section_have_the_button()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        // The driver dialog, the health thresholds and the advanced section; the rate cards have a plain Reset.
        Regex.Count(page, "<button [^>]*>Reset to defaults</button>").ShouldBe(3);
    }

    /// <summary>The simulator with one more setting, which its setup offers in a dialog.</summary>
    private sealed class DriverWithADialog : IMountDriverFactory, IDriverSettingsDescriptor
    {
        public const string Id = "Dialog";
        public const string Field = "dialogNumber";

        private readonly SimulatorDriverFactory _simulator = new();

        public string DriverId => Id;

        public bool UsesPort => false;

        public IDriverSettingsDescriptor Settings => this;

        public IReadOnlyList<DriverSettingField> Fields =>
            [.. _simulator.Settings.Fields, new(Field, SettingFieldType.Integer, "DialogNumber", Default: "4")];

        public void Validate(SlotSettings slot) => _simulator.Validate(slot);

        public MountDevice Create(SlotSettings slot, IMountClock clock, IHighResolutionWaiter waiter) =>
            _simulator.Create(slot, clock, waiter);
    }
}
