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
using GS.Mounts.Abstractions.Gamepad;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Gamepad;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>
/// One gamepad for the whole server: its buttons are mapped once, and the mount it drives is chosen. Buttons only.
/// </summary>
public sealed class GamepadTests : IDisposable
{
    private sealed class Pad : IGamepadDevice
    {
        public HashSet<string>? Held { get; set; } = [];

        public IReadOnlyList<string> Devices() => ["Pad one", "Pad two"];

        public IReadOnlySet<string>? Read(string? device) => Held is null ? null : new HashSet<string>(Held);
    }

    private readonly SessionHarness _h = new();
    private readonly Pad _pad = new();
    private readonly GamepadController _controller;

    public GamepadTests()
    {
        _h.Configure(1);
        _h.Configure(2);
        _controller = new GamepadController(_h.Settings, new SlotDirectory(_h.Slots, _h.Settings), _pad);
    }

    public void Dispose()
    {
        _controller.Dispose();
        _h.Dispose();
    }

    private void Use(int mount, bool on = true, Func<Dictionary<string, string>, Dictionary<string, string>>? map = null) =>
        _h.Settings.UpdateServer(_h.Settings.Server with
        {
            GamepadOn = on,
            GamepadMount = mount,
            GamepadButtons = map?.Invoke(new Dictionary<string, string>(_h.Settings.Server.GamepadButtons))
                             ?? _h.Settings.Server.GamepadButtons
        });

    private async Task Hold(params string[] buttons)
    {
        _pad.Held = [.. buttons];
        await _controller.PollAsync();
    }

    private SlewState Slew(int mount) => _h.Slots[mount].Mount.State.Read().Slew;

    // The mount itself, and not what was last read of it, which is a poll behind. The pad's poll returns when the
    // command it gave has been done, so a press that is taken has the mount moving by then, as the first test of
    // driving shows: one that leaves it at rest was not taken, and no wait is needed to see that.
    private bool Moving(int mount) => _h.Slots[mount].Mount.Layer.SlewState == SlewState.MoveAxis;

    private void Connect(int mount)
    {
        _h.Slots[mount].Connect(mount);
        _h.Slots[mount].Command(layer => layer.Tracking = true);
    }

    // ---- The settings --------------------------------------------------------------------------------------

    [Fact]
    public void The_pad_starts_off_with_no_mount_and_the_hat_on_the_directions()
    {
        var server = new ServerSettings();

        (server.GamepadOn, server.GamepadMount).ShouldBe((false, 0));
        server.GamepadButtons[nameof(GamepadAction.Up)].ShouldBe("Hat Up");
        server.GamepadButtons[nameof(GamepadAction.Left)].ShouldBe("Hat Left");
        SettingsValidator.Check(server).ShouldBeEmpty();
    }

    [Fact]
    public void An_action_that_does_not_exist_a_second_use_of_a_button_and_a_seventh_mount_are_refused()
    {
        SettingsValidator.Check(new ServerSettings { GamepadButtons = new() { ["Fly"] = "Button 1" } })
            .Any(p => p.Path == "gamepadButtons").ShouldBeTrue();
        SettingsValidator.Check(new ServerSettings
        {
            GamepadButtons = new() { [nameof(GamepadAction.Stop)] = "Button 1", [nameof(GamepadAction.Park)] = "Button 1" }
        }).Any(p => p.Path == "gamepadButtons").ShouldBeTrue();
        SettingsValidator.Check(new ServerSettings { GamepadMount = 7 }).Any(p => p.Path == "gamepadMount").ShouldBeTrue();
    }

    // ---- Driving a mount -----------------------------------------------------------------------------------

    [Fact]
    public async Task A_direction_button_moves_the_chosen_mount_while_held_and_stops_it_when_let_go()
    {
        Connect(1);
        Connect(2);
        Use(1);

        await Hold("Hat Right");
        Moving(1).ShouldBeTrue("the press is done when the poll returns");
        Moving(2).ShouldBeFalse();
        SessionHarness.Until(() => Slew(1) == SlewState.MoveAxis, "mount 1 to be moving", 20);
        Slew(2).ShouldNotBe(SlewState.MoveAxis);

        await Hold();
        SessionHarness.Until(() => Slew(1) != SlewState.MoveAxis, "mount 1 to stop", 20);
    }

    [Fact]
    public async Task Nothing_happens_with_the_pad_off_or_no_mount_chosen()
    {
        Connect(1);

        Use(1, on: false);
        await Hold("Hat Right");
        Moving(1).ShouldBeFalse("the pad is off");
        await Hold();
        Use(0);
        await Hold("Hat Right");

        Moving(1).ShouldBeFalse("no mount is chosen");
    }

    [Fact]
    public async Task Choosing_another_mount_lets_go_of_the_first()
    {
        Connect(1);
        Connect(2);
        Use(1);
        await Hold("Hat Right");
        SessionHarness.Until(() => Slew(1) == SlewState.MoveAxis, "mount 1 to be moving", 20);

        Use(2);
        await Hold();
        await Hold("Hat Right");

        SessionHarness.Until(() => Slew(1) != SlewState.MoveAxis, "mount 1 to stop", 20);
        SessionHarness.Until(() => Slew(2) == SlewState.MoveAxis, "mount 2 to be moving", 20);
    }

    [Fact]
    public async Task A_pad_that_goes_away_while_a_button_is_held_stops_the_mount()
    {
        Connect(1);
        Use(1);
        await Hold("Hat Right");
        SessionHarness.Until(() => Slew(1) == SlewState.MoveAxis, "mount 1 to be moving", 20);

        _pad.Held = null;
        await _controller.PollAsync();

        SessionHarness.Until(() => Slew(1) != SlewState.MoveAxis, "mount 1 to stop", 20);
    }

    [Fact]
    public async Task A_button_pressed_once_acts_once_however_long_it_is_held()
    {
        Connect(1);
        Use(1, map: m => { m[nameof(GamepadAction.Tracking)] = "Button 2"; return m; });
        var before = _h.Slots[1].Mount.State.Read().Tracking;
        // A pad whose commands are logged as the pages' are: each time tracking is asked for is an entry, made before
        // the poll that asked returns. Counted, they show how often the button acted, which tracking itself does not:
        // asked for three times, it would end as it does asked for once.
        using var controller = new GamepadController(
            _h.Settings, new SlotDirectory(_h.Slots, _h.Settings, monitor: _h.Monitor), _pad);

        for (var poll = 0; poll < 3; poll++)
        {
            _pad.Held = ["Button 2"];
            await controller.PollAsync();
        }

        _h.Monitor.Records
            .Count(r => r.Device == MonitorDevice.Ui && $"{r.Method} {r.Message}".Contains("ClickTrackingCommand"))
            .ShouldBe(1);
        SessionHarness.Until(() => _h.Slots[1].Mount.State.Read().Tracking != before, "tracking to change", 20);
    }

    [Fact]
    public async Task Speed_up_picks_the_next_move_rate()
    {
        Connect(1);
        Use(1, map: m => { m[nameof(GamepadAction.SpeedUp)] = "Button 3"; return m; });
        var before = new MountDashboardViewModel(new SlotDirectory(_h.Slots, _h.Settings).Panel(1)).MoveRate;

        await Hold("Button 3");

        _controller.CurrentMoveRate.ShouldBeGreaterThan(before);
    }

    // ---- Mapping -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Learning_takes_the_next_button_pressed_and_frees_it_from_any_other_action()
    {
        Use(0);
        _controller.BeginLearn(GamepadAction.Stop);
        _controller.Learning.ShouldBe(GamepadAction.Stop);

        await Hold("Hat Up"); // was Up's

        _controller.Learning.ShouldBeNull();
        var map = _h.Settings.Server.GamepadButtons;
        map[nameof(GamepadAction.Stop)].ShouldBe("Hat Up");
        map.ContainsKey(nameof(GamepadAction.Up)).ShouldBeFalse();
    }

    // The pad's choices are the person's, so each is in the log, as the other pages' are.
    [Fact]
    public void The_pad_s_choices_are_logged()
    {
        using var controller = new GamepadController(
            _h.Settings, new SlotDirectory(_h.Slots, _h.Settings), _pad, _h.Monitor);
        var view = new GamepadViewModel(_h.Settings, controller, _h.Monitor);

        view.ChooseMount(2);
        view.SetOn(true);
        view.Clear(GamepadAction.Up);
        view.ResetButtons();

        var said = _h.Monitor.Records.Where(r => r.Device == MonitorDevice.Ui).Select(r => r.Message).ToArray();
        said.ShouldBe(["GamepadMount|2", "GamepadOn|on", "GamepadClear|Up", "GamepadResetButtons"]);
    }

    [Fact]
    public void Choosing_a_pad_and_starting_or_cancelling_a_learn_are_logged()
    {
        using var controller = new GamepadController(
            _h.Settings, new SlotDirectory(_h.Slots, _h.Settings), _pad, _h.Monitor);
        var view = new GamepadViewModel(_h.Settings, controller, _h.Monitor);

        view.ChooseDevice("Pad two");
        view.ChooseDevice(null);
        view.Learn(GamepadAction.Stop);
        view.CancelLearn();

        var said = _h.Monitor.Records.Where(r => r.Device == MonitorDevice.Ui).Select(r => r.Message).ToArray();
        said.ShouldBe(["GamepadDevice|Pad two", "GamepadDevice|any", "GamepadLearn|Stop", "GamepadLearnCancelled"]);
    }

    // The panel cancels as it closes and as its page goes, whether or not a button was being learned.
    [Fact]
    public void Cancelling_with_no_button_being_learned_is_not_logged()
    {
        using var controller = new GamepadController(
            _h.Settings, new SlotDirectory(_h.Slots, _h.Settings), _pad, _h.Monitor);
        var view = new GamepadViewModel(_h.Settings, controller, _h.Monitor);

        view.CancelLearn();

        _h.Monitor.Records.Where(r => r.Device == MonitorDevice.Ui).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_button_that_is_learned_is_logged_with_the_action_it_went_to()
    {
        using var controller = new GamepadController(
            _h.Settings, new SlotDirectory(_h.Slots, _h.Settings), _pad, _h.Monitor);
        Use(0);
        controller.BeginLearn(GamepadAction.Stop);

        _pad.Held = ["Hat Up"];
        await controller.PollAsync();

        _h.Monitor.Records.Where(r => r.Device == MonitorDevice.Ui).Select(r => r.Message)
            .ShouldContain("GamepadLearned|Stop|Hat Up");
    }

    [Fact]
    public void The_remembered_GPS_port_and_Cartes_du_Ciel_address_are_logged_once_each_time_they_change()
    {
        RememberedChoices.Gps(_h.Settings, _h.Monitor, "COM7", 9600, 30);
        RememberedChoices.Gps(_h.Settings, _h.Monitor, "COM7", 9600, 30); // as it was: not logged again
        RememberedChoices.Cdc(_h.Settings, _h.Monitor, "192.168.0.5", 3300);
        RememberedChoices.Cdc(_h.Settings, _h.Monitor, "192.168.0.5", 3300);

        var server = _h.Settings.Server;
        (server.GpsPort, server.GpsBaud, server.GpsTimeout).ShouldBe(("COM7", 9600, 30));
        (server.CdcAddress, server.CdcPort).ShouldBe(("192.168.0.5", 3300));
        _h.Monitor.Records.Where(r => r.Device == MonitorDevice.Ui).Select(r => r.Message)
            .ShouldBe(["RememberGpsPort|COM7|9600|30", "RememberCdcAddress|192.168.0.5:3300"]);
    }

    [Fact]
    public async Task The_action_that_lost_its_button_is_told_of()
    {
        Use(0);
        _controller.BeginLearn(GamepadAction.Stop);
        await Hold("Hat Up");

        _controller.LostButton.ShouldBe(GamepadAction.Up);
        _controller.BeginLearn(GamepadAction.Park);
        _controller.LostButton.ShouldBeNull();
    }

    [Fact]
    public async Task Starting_to_learn_while_a_direction_is_held_stops_the_mount_and_letting_go_leaves_nothing_held()
    {
        Connect(1);
        Use(1);
        await Hold("Hat Right");
        Slew(1).ShouldBe(SlewState.MoveAxis);

        _controller.BeginLearn(GamepadAction.Park);
        await Hold("Hat Right");
        await Hold();

        Slew(1).ShouldNotBe(SlewState.MoveAxis);
        _controller.CancelLearn();
        await Hold("Hat Right");
        await Hold();
        Slew(1).ShouldNotBe(SlewState.MoveAxis);
    }

    [Fact]
    public async Task A_button_pressed_while_learning_does_not_also_drive_the_mount()
    {
        Connect(1);
        Use(1);
        _controller.BeginLearn(GamepadAction.Park);

        await Hold("Hat Right");

        Moving(1).ShouldBeFalse();
    }

    [Fact]
    public void The_pressed_buttons_can_be_shown_live()
    {
        _pad.Held = ["Button 4", "Hat Up"];

        _controller.Pressed.ShouldBe(["Button 4", "Hat Up"], ignoreOrder: true);
    }

    [Fact]
    public async Task The_window_shows_the_panel_with_its_choices_and_its_buttons()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            gamepad: _controller, settings: _h.Settings);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = await client.GetStringAsync("/gamepad");

        page.ShouldContain("name=\"gamepadOn\"");
        page.ShouldContain("name=\"gamepadMount\"");
        // The assignments are in a dialog behind a button.
        page.ShouldContain("name=\"gamepadAssign\"");
        page.ShouldNotContain("gamepad-map");
    }

    private async Task<string> HandCard(int slot)
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            gamepad: _controller, settings: _h.Settings);
        using var client = new HttpClient { BaseAddress = host.Address };
        var page = System.Net.WebUtility.HtmlDecode(await client.GetStringAsync($"/mount/{slot}"));
        return System.Text.RegularExpressions.Regex.Match(page, "<span class=\"action-state gamepad-state.*?</span>(?=\\s*</section>)", System.Text.RegularExpressions.RegexOptions.Singleline).Value;
    }

    [Fact]
    public async Task The_hand_control_has_a_button_to_give_the_pad_to_this_mount_and_ticks_when_it_has_it()
    {
        _h.Slots[1].Connect(1);
        Use(2);
        var button = await HandCard(1);
        // Another mount has it.
        button.ShouldContain("aria-pressed=\"false\"");
        button.ShouldContain("Use gamepad");
        button.ShouldNotContain("action-mark");

        Use(1);
        button = await HandCard(1);
        button.ShouldContain("aria-pressed=\"true\"");
        button.ShouldContain("action-mark");
        button.ShouldContain("gamepad-on");
    }

    // ---- The settings page and window ----------------------------------------------------------------------

    [Fact]
    public void The_page_changes_the_mount_the_pad_drives_and_clears_a_mapping()
    {
        var view = new GamepadViewModel(_h.Settings, _controller);

        view.ChooseMount(2);
        view.SetOn(true);
        view.Clear(GamepadAction.Up);

        var server = _h.Settings.Server;
        (server.GamepadMount, server.GamepadOn).ShouldBe((2, true));
        server.GamepadButtons.ContainsKey(nameof(GamepadAction.Up)).ShouldBeFalse();
        view.ButtonOf(GamepadAction.Left).ShouldBe("Hat Left");
        view.ButtonOf(GamepadAction.Up).ShouldBeNull();
    }
}
/// <summary>Windows gives every pad the same name, so the pads are told apart by what else is known of them.</summary>
public sealed class PadLabelTests
{
    [Fact]
    public void Pads_with_one_name_get_labels_that_differ()
    {
        var labels = WinmmGamepad.Label([(1, "Microsoft PC-joystick driver", 0x0B05, 0x4500), (2, "Microsoft PC-joystick driver", 0x045E, 0x028E)]);

        labels[1].ShouldNotBe(labels[2]);
        labels[2].ShouldContain("045E:028E");
    }

    [Fact]
    public void The_same_make_twice_is_told_apart_by_its_place()
    {
        var labels = WinmmGamepad.Label([(1, "Pad", 1, 2), (2, "Pad", 1, 2)]);

        labels[1].ShouldNotBe(labels[2]);
    }
}
