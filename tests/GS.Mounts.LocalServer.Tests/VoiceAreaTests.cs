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
using System.Resources;
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Settings;
using GS.Mounts.Localization;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What is spoken for the pages' buttons, and the areas a mount can leave unsaid.</summary>
public sealed class VoiceAreaTests : IDisposable
{
    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();

        public IReadOnlyList<string> Voices() => [];

        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
    }

    private readonly Speaker _speaker = new();
    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;

    public VoiceAreaTests()
    {
        var voice = new VoiceAnnouncer(_h.Settings, _speaker, _h.Monitor);
        _slots = new SlotManager(_h.Services with { Voice = voice });
        _h.Configure(1, s => s with { Voice = true });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private string[] Said => [.. _speaker.Said];

    private SlotDirectory Directory => new(_slots, _h.Settings);

    private SlotSetup Setup => new(_slots, _h.Settings, _h.Services.Drivers);

    private MountDashboardViewModel Dashboard() => new(Directory.Panel(1));

    private void Hear(string text) => SessionHarness.Until(
        () => Said.Contains($"1, {text}"), $"\"{text}\" to be said; heard {string.Join(" | ", Said)}");

    private int Times(string text) => Said.Count(s => s == $"1, {text}");

    // Speech is queued: what is said last shows that all before it has been.
    private void Settle()
    {
        _h.Settings.UpdateSlot(1, s => s with { VoiceMuted = [] });
        Directory.Panel(1).Announce(MountAnnouncement.SettingsSaved);
        Hear("settings saved");
    }

    // ---- Areas -----------------------------------------------------------------------------------------

    [Fact]
    public void Every_area_is_spoken_unless_turned_off() =>
        new SlotSettings { Slot = 1 }.VoiceMuted.ShouldBeEmpty();

    [Fact]
    public void Everything_that_can_be_said_belongs_to_an_area_and_has_words_in_every_language()
    {
        var words = new ResourceManager(typeof(Strings));
        foreach (var what in Enum.GetValues<MountAnnouncement>())
        {
            Enum.IsDefined(what.Area()).ShouldBeTrue(what.ToString());
            foreach (var language in SettingsValidator.Languages)
                words.GetString("Say" + what, CultureInfo.GetCultureInfo(language))
                    .ShouldNotBeNullOrWhiteSpace($"{what} in {language}");
        }
        Enum.GetValues<MountAnnouncement>().Select(w => w.Area()).Distinct().Count()
            .ShouldBe(Enum.GetValues<VoiceArea>().Length);
    }

    [Theory]
    [InlineData(MountAnnouncement.Parked)]
    [InlineData(MountAnnouncement.ParkSet)]
    public void The_spoken_park_lines_name_the_place_in_every_language(MountAnnouncement what)
    {
        var words = new ResourceManager(typeof(Strings));
        foreach (var language in SettingsValidator.Languages)
        {
            var culture = CultureInfo.GetCultureInfo(language);
            string.Format(culture, words.GetString("Say" + what, culture).ShouldNotBeNull(), "Roof")
                .ShouldContain("Roof", Case.Sensitive, $"{what} in {language}");
        }
    }

    [Theory]
    [InlineData(MountAnnouncement.Connected, VoiceArea.Connection)]
    [InlineData(MountAnnouncement.Abort, VoiceArea.Slewing)]
    [InlineData(MountAnnouncement.Stop, VoiceArea.Slewing)]
    [InlineData(MountAnnouncement.SpiralNew, VoiceArea.Slewing)]
    [InlineData(MountAnnouncement.Lunar, VoiceArea.Tracking)]
    [InlineData(MountAnnouncement.Home, VoiceArea.ParkAndHome)]
    [InlineData(MountAnnouncement.SlewPark, VoiceArea.ParkAndHome)]
    [InlineData(MountAnnouncement.MoveUp, VoiceArea.HandControl)]
    [InlineData(MountAnnouncement.GuideNorth, VoiceArea.GuidePulses)]
    [InlineData(MountAnnouncement.PierEast, VoiceArea.SyncAndPier)]
    [InlineData(MountAnnouncement.Error, VoiceArea.Errors)]
    [InlineData(MountAnnouncement.LimitReached, VoiceArea.Limits)]
    [InlineData(MountAnnouncement.SettingsImported, VoiceArea.Setup)]
    public void Each_is_in_the_area_expected(MountAnnouncement what, VoiceArea area) => what.Area().ShouldBe(area);

    [Fact]
    public void An_area_turned_off_is_not_heard_and_the_others_are()
    {
        _h.Settings.UpdateSlot(1, s => s with { VoiceMuted = [VoiceArea.Tracking] });
        _slots[1].Connect(1);

        _slots[1].Command(layer => layer.Tracking = true);
        Directory.Panel(1).Announce(MountAnnouncement.Synced);
        Directory.Panel(1).Announce(MountAnnouncement.TrackingOn);
        Settle();

        Times("synced").ShouldBe(1);
        Times("tracking on").ShouldBe(0);
    }

    // A limit stop is a safety event: errors can be muted and it still heard, or the other way about.
    [Theory]
    [InlineData(VoiceArea.Errors, 1)]
    [InlineData(VoiceArea.Limits, 0)]
    public void A_limit_is_muted_with_its_own_area_and_not_with_errors(VoiceArea muted, int heard)
    {
        _h.Settings.UpdateSlot(1, s => s with { VoiceMuted = [muted] });
        _slots[1].Connect(1);

        Directory.Panel(1).Announce(MountAnnouncement.LimitReached);
        Directory.Panel(1).Announce(MountAnnouncement.Synced);
        Settle();

        Times("limit").ShouldBe(heard);
        Times("synced").ShouldBe(1);
    }

    [Fact]
    public void The_choice_is_saved_with_the_mount()
    {
        _h.Settings.UpdateSlot(1, s => s with { VoiceMuted = [VoiceArea.HandControl, VoiceArea.Errors] });
        var files = new SettingsFiles(_h.Settings, ["Simulator"], _ => false);
        var file = files.ExportSlot(1);
        file.ShouldContain("handControl");

        files.ImportSlot(2, file);

        _h.Settings.GetSlot(2).VoiceMuted.ShouldBe([VoiceArea.HandControl, VoiceArea.Errors]);
        Should.Throw<SettingsException>(() => _h.Settings.UpdateSlot(2, s => s with { VoiceMuted = null! }));
    }

    // ---- The buttons -----------------------------------------------------------------------------------

    [Fact]
    public void Connecting_and_disconnecting_are_said_once_however_many_clients()
    {
        _slots[1].Connect(1);
        _slots[1].Connect(2);
        _slots[1].Disconnect(1);
        _slots[1].Disconnect(2);

        Hear("disconnected");
        Times("connected").ShouldBe(1);
        Times("disconnected").ShouldBe(1);
    }

    [Fact]
    public async Task The_direction_pad_says_which_way()
    {
        _slots[1].Connect(1);
        var view = Dashboard();
        (Axis, int)[] upLeft = [(Axis.Axis1, 1), (Axis.Axis2, 1)];
        (Axis, int)[] down = [(Axis.Axis2, -1)];

        view.FlipNorthSouth = true; // the button pressed is named, whichever way the axis then turns
        await view.Press(upLeft);
        await view.Release(upLeft);
        await view.Press(down);
        await view.Release(down);

        Hear("moving down");
        Times("moving up left").ShouldBe(1);
    }

    [Fact]
    public async Task One_click_says_the_direction_as_it_starts_and_not_as_it_stops()
    {
        _slots[1].Connect(1);
        var view = Dashboard();
        view.OneClick = true;
        (Axis, int)[] right = [(Axis.Axis1, -1)];

        await view.Press(right);
        await view.Press(right);
        Settle();

        Times("moving right").ShouldBe(1);
    }

    [Fact]
    public void The_hand_control_s_choices_are_said()
    {
        var view = Dashboard();

        view.MoveRate = 2;
        view.ChooseOneClick(true);
        view.ChooseOneClick(false);
        view.ChooseFlipEastWest(true);
        view.ChooseFlipNorthSouth(false);

        Hear($"move rate {2} degrees per second");
        Hear("one click on");
        Hear("one click off");
        Hear("flip east west on");
        Hear("flip north south off");
        (view.FlipEastWest, view.OneClick).ShouldBe((true, false));
    }

    // What is spoken and shown for a refused command is also logged, as an error, with the command's name.
    [Fact]
    public void A_refused_command_is_logged_as_an_error()
    {
        var view = new MountDashboardViewModel(new SlotDirectory(_slots, _h.Settings, monitor: _h.Monitor).Panel(1));
        view.TargetRightAscension = "not a number";

        view.SlewCommand.Execute(null);

        var entry = _h.Monitor.Records.Single(e => e.Type == MonitorType.Error);
        entry.Method.ShouldBe("Slew");
        entry.Message.ShouldContain("Right ascension must be a number");
    }

    [Fact]
    public void The_phone_s_rate_buttons_are_not_said()
    {
        var phone = new MountDashboardViewModel(Directory.Panel(1)) { SpeakRate = false };

        phone.MoveRate = 2;
        // A later announcement shows that all before it has been spoken.
        phone.ChooseOneClick(true);

        Hear("one click on");
        Times($"move rate {2} degrees per second").ShouldBe(0);
    }

    // Setting a switch as the page remembers it is not a person choosing it.
    [Fact]
    public void A_remembered_switch_is_not_announced()
    {
        var view = Dashboard();

        (view.OneClick, view.FlipEastWest, view.FlipNorthSouth) = (true, true, true);
        Settle();

        Said.Length.ShouldBe(1);
    }

    [Fact]
    public async Task A_guide_button_is_said_once_however_long_it_is_held()
    {
        _slots[1].Connect(1);
        // A pulse is refused unless the mount tracks, and a button whose pulse is refused pulses no more.
        _slots[1].Command(layer => layer.Tracking = true);
        _h.Settings.UpdateSlot(1, s => s with
        {
            GuidePulses = [.. Enumerable.Repeat(new GuidePulse(0.5, 20, 20), SlotSettings.MoveRateCount)]
        });
        var (panel, meddle) = MeddledPanel.Around(Directory.Panel(1));
        var pulses = 0;
        meddle.Before = (method, _) =>
        {
            if (method == "PulseGuide") Interlocked.Increment(ref pulses);
        };
        var view = new MountDashboardViewModel(panel);
        view.PulseChoice = 1;

        var held = view.StartPulses(GuideDirection.East);
        // Held until a second pulse has been asked for, however long that takes here: one would be said once whatever.
        SessionHarness.Until(() => Volatile.Read(ref pulses) >= 2, "a second pulse while the button is held");
        view.StopPulses(GuideDirection.East);
        await held;
        view.PulseOnce(GuideDirection.North);
        view.PulseChoice = 0;

        Hear("pulse rate from the mount setting");
        Times($"pulse rate {0.5} degrees per second").ShouldBe(1);
        Times("guide east").ShouldBe(1);
        Times("guide north").ShouldBe(1);
    }

    [Fact]
    public void A_refused_command_says_error()
    {
        var view = Dashboard(); // not connected

        view.ParkCommand.Execute(null);

        view.ErrorMessage.ShouldNotBeNull();
        Hear("error");
    }

    [Fact]
    public void Auto_home_and_the_park_position_are_said()
    {
        _slots[1].Connect(1);
        var view = Dashboard();
        var panel = Directory.Panel(1);

        panel.SaveParkPosition(null, new ParkPosition("Roof", new(10, 20)));
        view.ChoosePark("Roof");
        view.ChoosePark("Default");
        panel.DeleteParkPosition("Roof");
        view.AutoHomeCommand.Execute(null);

        Hear("park position Roof saved");
        Hear("park position Roof chosen");
        Hear("park position Default chosen");
        Hear("park position Roof deleted");
        Hear("auto home");
    }

    [Fact]
    public void The_spiral_buttons_are_said()
    {
        _slots[1].Connect(1);
        var view = Dashboard();

        view.SpiralNew();
        view.SpiralOut();
        view.SpiralIn();
        view.SpiralClear();

        Hear("new spiral search");
        Hear("spiral out");
        Hear("spiral in");
        Hear("spiral search cleared");
    }

    [Fact]
    public void Saving_and_resetting_on_the_setup_page_are_said()
    {
        var view = new SlotSetupViewModel(Setup, 1);

        view.ResetPart(SetupPart.MoveRates);
        view.ResetRates();
        view.Save().ShouldBeTrue(view.ErrorMessage);
        view.AnnounceImported();

        Hear("settings imported");
        Times("reset to defaults").ShouldBe(2);
        Times("settings saved").ShouldBe(1);
    }

    // ---- The setup page --------------------------------------------------------------------------------

    [Fact]
    public void The_boxes_are_saved_with_the_page()
    {
        var view = new SlotSetupViewModel(Setup, 1);
        Enum.GetValues<VoiceArea>().ShouldAllBe(area => view.Speaks(area));

        view.SetSpeaks(VoiceArea.Setup, false);
        view.SetSpeaks(VoiceArea.Connection, false);
        view.SetSpeaks(VoiceArea.Setup, true);
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(1).VoiceMuted.ShouldBe([VoiceArea.Connection]);
        new SlotSetupViewModel(Setup, 1).Speaks(VoiceArea.Connection).ShouldBeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_Voice_section_has_a_box_for_each_area_all_ticked(bool voice)
    {
        _h.Configure(1, s => s with { Voice = voice });
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, Directory, _h.Monitor, new CircuitTracker(_h.Clock), Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        var group = Regex.Match(page, "<fieldset class=\"voice-areas\"([^>]*)>(.*?)</fieldset>", RegexOptions.Singleline);
        group.Success.ShouldBeTrue();
        group.Groups[1].Value.Contains("disabled").ShouldBe(!voice);
        var boxes = Regex.Matches(group.Groups[2].Value, "<input [^>]*type=\"checkbox\"[^>]*>");
        boxes.Count.ShouldBe(10);
        boxes.ShouldAllBe(b => b.Value.Contains("checked"));
        foreach (var name in new[]
                 {
                     "Connection", "Slewing", "Tracking", "Park and home", "Hand control", "Guide pulses",
                     "Sync and pier side", "Errors", "Limits", "Setup"
                 })
            group.Groups[2].Value.ShouldContain(name);
    }
}
