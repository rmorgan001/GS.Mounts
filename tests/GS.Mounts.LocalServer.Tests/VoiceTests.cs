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

    private void Hear(string text) => SessionHarness.Until(() =>
    {
        _voice.Watch(_slots);
        return Said.Any(s => s.Contains(text, StringComparison.Ordinal));
    }, $"\"{text}\" to be said; heard {string.Join(" | ", Said)}");

    [Fact]
    public void It_is_off_unless_turned_on()
    {
        new SlotSettings { Slot = 1 }.Voice.ShouldBeFalse();
        Connect(1, voice: false);

        _slots[1].Command(layer => layer.Tracking = true);
        _slots[1].Command(layer => layer.AbortSlew());
        Thread.Sleep(200);
        _voice.Watch(_slots);

        Said.ShouldBeEmpty();
    }

    [Fact]
    public void A_mount_with_it_on_names_itself_and_what_happened()
    {
        Connect(2);

        _slots[2].Command(layer => layer.Tracking = true);

        Hear("GS Mount 2, tracking on");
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

        Hear("GS Mount 3, tracking on");
        Said.ShouldAllBe(s => !s.StartsWith("GS Mount 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Commands_that_leave_no_trace_in_the_state_are_said_as_they_happen()
    {
        Connect(1);
        _slots[1].Command(layer => layer.Tracking = true);
        var here = _slots[1].Mount.State.Read().RaDec;

        _slots[1].Command(layer => layer.SyncToCoordinates(here));
        Hear("GS Mount 1, synced");
        _slots[1].Command(layer => layer.SetPark());
        Hear("GS Mount 1, park set");
        _slots[1].Command(layer => layer.AbortSlew());
        Hear("GS Mount 1, abort");
        _slots[1].EmergencyStop();
        Hear("GS Mount 1, stop");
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

        Hear("GS Mount 1, tracking on");
        Hear("GS Mount 2, tracking on");
        var one = _speaker.Said.Last(s => s.Text.StartsWith("GS Mount 1", StringComparison.Ordinal));
        (one.Voice, one.Volume).ShouldBe(("George", 80));
        var two = _speaker.Said.Last(s => s.Text.StartsWith("GS Mount 2", StringComparison.Ordinal));
        (two.Voice, two.Volume).ShouldBe(("Anna", 20));
    }

    [Theory]
    [InlineData("EQ6-R", "EQ6-R, tracking on")]
    [InlineData("", "GS Mount 3, tracking on")]
    [InlineData("Mount 3", "Mount 3, tracking on")]
    public void A_mount_is_called_by_its_name_if_it_has_one(string name, string heard)
    {
        Connect(3);
        _h.Settings.UpdateSlot(3, s => s with { DisplayName = name });

        _slots[3].Command(layer => layer.Tracking = true);

        Hear(heard);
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
        using var speech = new WindowsSpeech();

        speech.Voices().ShouldBeUnique();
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
        view.TryVoice("voice active");
        _speaker.Said.Last().ShouldBe(("EQ6-R, voice active", "Anna", 30));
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

        var server = WebUtility.HtmlDecode(await client.GetStringAsync("/settings"));
        var setup = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/1/setup"));

        foreach (var words in new[] { "Volume", "Anna", "George", "Test voice" }) server.ShouldNotContain(words);
        var voice = System.Text.RegularExpressions.Regex
            .Matches(setup, "<section[^>]*>(.*?)</section>", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).Single(c => c.Contains("Voice</h3>"));
        foreach (var words in new[] { "Voice announcements", "Volume", "Anna", "George", "Test voice" })
            voice.ShouldContain(words);
        voice.ShouldNotContain(">Name <input");
        // The name heads the first card, named for the slot.
        var first = System.Text.RegularExpressions.Regex.Match(
            setup, "<div class=\"cards settings\">\\s*<section[^>]*>(.*?)</section>",
            System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
        first.ShouldContain("GS Mount 1</h3>");
        System.Text.RegularExpressions.Regex.IsMatch(first, "</h3>\\s*<label[^>]*>Name <input").ShouldBeTrue(first);
        System.Text.RegularExpressions.Regex.Matches(setup, ">Name <input").Count.ShouldBe(1);
    }
}
