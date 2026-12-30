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
using System.Net;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Voice announcements: chosen per mount, off unless turned on.</summary>
public sealed class VoiceTests : IDisposable
{
    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<(string Text, string Voice, int Volume)> Said { get; } = new();
        public bool Broken { get; set; }

        public IReadOnlyList<string> Voices() => ["Anna", "George"];

        public void Say(string text, string voice, int volume)
        {
            if (Broken) throw new InvalidOperationException("No sound card");
            Said.Enqueue((text, voice, volume));
        }
    }

    private readonly Speaker _speaker = new();
    private readonly SessionHarness _h = new();
    private readonly VoiceAnnouncer _voice;
    private readonly SlotManager _slots;

    public VoiceTests()
    {
        _voice = new VoiceAnnouncer(_h.Settings, _speaker, _h.Monitor);
        _slots = new SlotManager(_h.Services with { Voice = _voice });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private string[] Said => [.. _speaker.Said.Select(s => s.Text)];

    private void Connect(int slot, bool voice = true)
    {
        _h.Configure(slot, s => s with { Voice = voice });
        _slots[slot].Connect(slot);
        _voice.Watch(_slots);
    }

    private void Hear(string text, int seconds = 30) => SessionHarness.Until(() =>
    {
        _voice.Watch(_slots);
        return Said.Any(s => s.Contains(text, StringComparison.Ordinal));
    }, $"\"{text}\" to be said; heard {string.Join(" | ", Said)}", seconds);

    [Fact]
    public void It_is_off_unless_turned_on()
    {
        new SlotSettings { Slot = 1 }.Voice.ShouldBeFalse();
        Connect(1, voice: false);

        _slots[1].Command(layer => layer.Tracking = true);
        _slots[1].Command(layer => layer.AbortSlew());
        // The watch tells of what the mount's state shows, which is a poll behind the command.
        SessionHarness.Until(() => Tracks(1), "tracking to show");
        _voice.Watch(_slots);

        // What is said is said in the order it was asked for. Another mount's word, asked for after all of that and
        // heard, shows that nothing of this mount's was before it: no wait of any length would show that.
        Connect(2);
        Hear("2, connected");
        Said.ShouldAllBe(s => s.StartsWith("2, "));
    }

    private bool Tracks(int slot)
    {
        try { return _slots[slot].Mount.State.Current.Tracking; }
        catch (GS.Mounts.Abstractions.State.PositionStaleException) { return false; }
    }

    [Fact]
    public void The_server_s_voice_switch_is_on_unless_turned_off()
    {
        new ServerSettings().VoiceOn.ShouldBeTrue();
    }

    [Fact]
    public void With_the_server_s_voice_off_no_mount_speaks_and_with_it_on_again_they_do()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { VoiceOn = false });
        Connect(1);
        Connect(2);

        _slots[1].Command(layer => layer.Tracking = true);
        _slots[2].Command(layer => layer.Tracking = true);
        // The watch tells of what the mounts' states show, which is a poll behind the commands.
        SessionHarness.Until(() => Tracks(1) && Tracks(2), "tracking to show");
        _voice.Watch(_slots);

        // The mounts' own settings were left as they were.
        _h.Settings.GetSlot(1).Voice.ShouldBeTrue();
        _h.Settings.UpdateServer(_h.Settings.Server with { VoiceOn = true });
        _slots[1].Command(layer => layer.Tracking = false);
        Hear("1, tracking off");
        // What is said is said in the order it was asked for: anything let through with the voice off, the mounts
        // connecting or tracking, would have been said before this, and would be here with it.
        Said.ShouldBe(["1, tracking off"]);
    }

    [Fact]
    public void A_mount_with_it_on_names_itself_and_what_happened()
    {
        Connect(2);

        _slots[2].Command(layer => layer.Tracking = true);

        Hear("2, tracking on");
        var said = _speaker.Said.Last();
        (said.Voice, said.Volume).ShouldBe(("", 50));
    }

    [Fact]
    public void Only_the_mounts_with_it_on_are_heard()
    {
        Connect(1, voice: false);
        Connect(3);

        _slots[1].Command(layer => layer.Tracking = true);
        _slots[3].Command(layer => layer.Tracking = true);

        Hear("3, tracking on");
        Said.ShouldAllBe(s => !s.StartsWith("1", StringComparison.Ordinal));
    }

    [Fact]
    public void Commands_that_leave_no_trace_in_the_state_are_said_as_they_happen()
    {
        Connect(1);
        _slots[1].Command(layer => layer.Tracking = true);
        var here = _slots[1].Mount.State.Read().RaDec;

        _slots[1].Command(layer => layer.SyncToCoordinates(here));
        Hear("1, synced");
        _slots[1].Command(layer => layer.SetPark());
        Hear("1, park position Default1 set");
        _slots[1].Command(layer => layer.AbortSlew());
        Hear("1, abort");
        _slots[1].EmergencyStop();
        Hear("1, stop");
    }

    // The mount starts at 90, 90, where both of these are.
    [Theory]
    [InlineData(null, "1, parked at Default")]
    [InlineData("Wall", "1, parked at Wall")]
    public void Parked_is_said_with_the_name(string? chosen, string words)
    {
        _h.Configure(1, s => s with
        {
            Voice = true,
            Park = s.Park with { Positions = [new ParkPosition("Wall", new(90, 90))], Name = chosen }
        });
        _slots[1].Connect(1);
        // Nothing is said of the first state seen: once tracking is heard, a state from before the park has been.
        _slots[1].Command(layer => layer.Tracking = true);
        SessionHarness.Until(() => Tracks(1), "tracking to show");
        _voice.Watch(_slots);
        _slots[1].Command(layer => layer.Tracking = false);
        Hear("1, tracking off");

        _slots[1].Command(layer => { _ = layer.Park(); });

        Hear(words);
    }

    [Fact]
    public void Each_mount_has_its_own_voice_and_volume_as_they_are_now()
    {
        Connect(1);
        Connect(2);
        _h.Settings.UpdateSlot(1, s => s with { VoiceName = "George", VoiceVolume = 80 });
        _h.Settings.UpdateSlot(2, s => s with { VoiceName = "Anna", VoiceVolume = 20 });

        _slots[1].Command(layer => layer.Tracking = true);
        _slots[2].Command(layer => layer.Tracking = true);

        Hear("1, tracking on");
        Hear("2, tracking on");
        var one = _speaker.Said.Last(s => s.Text.StartsWith("1", StringComparison.Ordinal));
        (one.Voice, one.Volume).ShouldBe(("George", 80));
        var two = _speaker.Said.Last(s => s.Text.StartsWith("2", StringComparison.Ordinal));
        (two.Voice, two.Volume).ShouldBe(("Anna", 20));
    }

    [Theory]
    [InlineData("EQ6-R")]
    [InlineData("")]
    public void A_mount_is_called_by_its_number_whatever_its_name(string name)
    {
        Connect(3);
        _h.Settings.UpdateSlot(3, s => s with { DisplayName = name });

        _slots[3].Command(layer => layer.Tracking = true);

        Hear("3, tracking on");
        Said.ShouldAllBe(s => !s.Contains("EQ6-R", StringComparison.Ordinal));
    }

    // Speech must never get in the way of a mount.
    [Fact]
    public void A_broken_voice_harms_nothing()
    {
        _speaker.Broken = true;
        Connect(1);

        Should.NotThrow(() => _slots[1].Command(layer => layer.SetPark()));
        Should.NotThrow(() => _voice.Watch(_slots));
        SessionHarness.Until(
            () => _h.Monitor.Entries.Any(e => e.Message.Contains("No sound card")), "the warning");
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void A_volume_outside_0_to_100_is_refused(int volume)
    {
        _h.Configure(1);

        Should.Throw<SettingsException>(() => _h.Settings.UpdateSlot(1, s => s with { VoiceVolume = volume }));
    }

    // Windows lists some voices once for each place it keeps them.
    [Fact]
    public void Windows_voices_are_each_listed_once()
    {
        // What a computer that keeps one of its voices in two places answers, and one with no name.
        WindowsSpeech.Listed(["Hazel", "Zira", "Hazel", null]).ShouldBe(["Hazel", "Zira"]);
    }

    // ---- What gives way --------------------------------------------------------------------------------

    // A speaker that answers nothing until released, as a stuck sound system does.
    private sealed class Stuck : ISpeech
    {
        public ManualResetEventSlim Release { get; } = new();
        public ConcurrentQueue<(string Text, bool Urgent)> Said { get; } = new();

        public IReadOnlyList<string> Voices() => [];

        public void Say(string text, string voice, int volume) => Take(text, urgent: false);

        public void SayUrgent(string text, string voice, int volume) => Take(text, urgent: true);

        private void Take(string text, bool urgent)
        {
            Release.Wait(TimeSpan.FromSeconds(20));
            Said.Enqueue((text, urgent));
        }
    }

    [Theory]
    [InlineData(MountAnnouncement.Error, "error")]
    [InlineData(MountAnnouncement.Stop, "stop")]
    [InlineData(MountAnnouncement.Abort, "abort")]
    [InlineData(MountAnnouncement.LimitReached, "limit")]
    public void A_fault_or_a_stop_has_room_after_button_presses_have_filled_the_queue(
        MountAnnouncement what, string words)
    {
        _h.Configure(1, s => s with { Voice = true });
        var stuck = new Stuck();
        var voice = new VoiceAnnouncer(_h.Settings, stuck, _h.Monitor);

        for (var i = 0; i < 30; i++) voice.Say(1, MountAnnouncement.GuideNorth);
        voice.Say(1, what);
        stuck.Release.Set();

        SessionHarness.Until(() => stuck.Said.Count == 13, "twelve presses and what followed them");
        stuck.Said.Last().ShouldBe(($"1, {words}", true));
        stuck.Said.Take(12).ShouldAllBe(s => !s.Urgent);
    }

    // GSServer speaks "limit" when an axis limit is passed; here that stop was only "error".
    [Fact]
    [Trait("Category", "Slow")]
    public void A_passed_limit_is_spoken_as_a_limit_and_not_as_an_error()
    {
        Connect(1);
        var panel = new MountPanel(_slots[1], _h.Settings, new PulseHistory());
        panel.SetTracking(true);
        var west = (panel.Read().Snapshot!.SiderealTimeHours - 4.5 + 24) % 24;
        _h.Settings.UpdateSlot(1, s => s with
        {
            Limits = new LimitSettings(30, 45, 45),
            LimitActions = new LimitActionSettings { HorizonLimitsSlews = false }
        });
        _slots[1].ApplySettings();

        panel.Slew(new EquatorialCoordinates(west, 10));

        // The slew has to get there first.
        Hear("1, limit", 90);
        Said.ShouldNotContain("1, error");
    }

    // When Windows' speech has too much waiting, what is old gives way, but not a fault or a stop.
    [Fact]
    public void Newer_words_do_not_push_aside_what_is_urgent()
    {
        WindowsSpeech.Dropped<string>([("moving up", false), ("error", true), ("moving down", false)])
            .ShouldBe(["moving up", "moving down"]);
        WindowsSpeech.Dropped<string>([("error", true), ("stop", true)]).ShouldBe(["error"]);
        WindowsSpeech.Dropped<string>([]).ShouldBeEmpty();
    }

    // ---- The pages -------------------------------------------------------------------------------------

    [Fact]
    public void Setup_turns_it_on_for_one_mount()
    {
        var view = new SlotSetupViewModel(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 4);
        view.Voice.ShouldBeFalse();
        view.Voice = true;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(4).Voice.ShouldBeTrue();
    }

    [Fact]
    public void Setup_saves_name_voice_and_volume_and_can_try_them_before_saving()
    {
        var view = new SlotSetupViewModel(
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 4, speech: _speaker);
        view.CanSpeak.ShouldBeTrue();
        view.Voices.ShouldBe(["Anna", "George"]);
        (view.VoiceName, view.VoiceVolume).ShouldBe(("", 50));

        (view.DisplayName, view.VoiceName, view.VoiceVolume) = ("EQ6-R", "Anna", 30);
        view.TryVoice("4, voice active");
        _speaker.Said.Last().ShouldBe(("4, voice active", "Anna", 30));
        _h.Settings.GetSlot(4).VoiceName.ShouldBeEmpty();
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(4);
        (saved.DisplayName, saved.VoiceName, saved.VoiceVolume).ShouldBe(("EQ6-R", "Anna", 30));
    }

    [Fact]
    public void A_voice_that_cannot_be_tried_says_why()
    {
        _speaker.Broken = true;
        var view = new SlotSetupViewModel(
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, speech: _speaker);

        view.TryVoice("voice active");

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("No sound card");
    }

    [Fact]
    public async Task The_pages_have_the_options()
    {
        _h.Configure(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_h.Slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock),
            setup: new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers),
            server: new ServerSetup(_h.Settings, _h.Clock, port), speech: _speaker);
        using var client = new HttpClient { BaseAddress = host.Address };

        // Without Blazor's comments, whose encoded state may spell any short word by chance.
        var server = System.Text.RegularExpressions.Regex.Replace(
            WebUtility.HtmlDecode(await client.GetStringAsync("/settings")), "<!--.*?-->", "",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        var setup = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        // The server's page has no volume or test of its own, and offers the voices only to read the guided tours.
        foreach (var words in new[] { "Volume", "Test voice" }) server.ShouldNotContain(words);
        var tourVoice = System.Text.RegularExpressions.Regex.Match(server, "<select[^>]*name=\"TourVoice\".*?</select>",
            System.Text.RegularExpressions.RegexOptions.Singleline).Value;
        foreach (var words in new[] { "Anna", "George" }) tourVoice.ShouldContain(words);
        var voice = System.Text.RegularExpressions.Regex
            .Matches(setup, "<section[^>]*>(.*?)</section>", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).Single(c => c.Contains("Voice</h3>"));
        foreach (var words in new[] { "Voice announcements", "Volume", "Anna", "George", "Test voice" })
            voice.ShouldContain(words);
        voice.ShouldNotContain(">Name <input");
        // The name heads the first card, named for the slot.
        var first = System.Text.RegularExpressions.Regex.Match(
            setup, "<div class=\"cards settings\"[^>]*>\\s*<section[^>]*>(.*?)</section>",
            System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        first.ShouldContain("GS Mount 1</h3>");
        System.Text.RegularExpressions.Regex.IsMatch(first, "</h3>(?:\\s|<!--.*?-->|<div class=\"setting-help\"[^>]*>)*<label[^>]*>Name <input").ShouldBeTrue(first);
        System.Text.RegularExpressions.Regex.Matches(setup, ">Name <input").Count.ShouldBe(1);
    }
}
