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

        Hear("Mount 2, tracking on");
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

        Hear("Mount 3, tracking on");
        Said.ShouldAllBe(s => !s.StartsWith("Mount 1", StringComparison.Ordinal));
    }

    [Fact]
    public void Commands_that_leave_no_trace_in_the_state_are_said_as_they_happen()
    {
        Connect(1);
        _slots[1].Command(layer => layer.Tracking = true);
        var here = _slots[1].Mount.State.Read().RaDec;

        _slots[1].Command(layer => layer.SyncToCoordinates(here));
        Hear("Mount 1, synced");
        _slots[1].Command(layer => layer.SetPark());
        Hear("Mount 1, park set");
        _slots[1].Command(layer => layer.AbortSlew());
        Hear("Mount 1, abort");
        _slots[1].EmergencyStop();
        Hear("Mount 1, stop");
    }

    [Fact]
    public void Voice_and_volume_come_from_the_servers_settings_as_they_are_now()
    {
        Connect(1);
        _h.Settings.UpdateServer(_h.Settings.Server with { VoiceName = "George", VoiceVolume = 80 });

        _slots[1].Command(layer => layer.Tracking = true);

        Hear("tracking on");
        var said = _speaker.Said.Last();
        (said.Voice, said.Volume).ShouldBe(("George", 80));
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
    public void A_volume_outside_0_to_100_is_refused(int volume) =>
        Should.Throw<SettingsException>(() => _h.Settings.UpdateServer(_h.Settings.Server with { VoiceVolume = volume }));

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
    public void The_settings_page_saves_voice_and_volume_and_can_try_them()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5000), _speaker);
        view.Voices.ShouldBe(["Anna", "George"]);
        (view.VoiceName, view.VoiceVolume).ShouldBe(("", 50));

        (view.VoiceName, view.VoiceVolume) = ("Anna", 30);
        view.TryVoice();
        _speaker.Said.Last().ShouldBe(("Voice active", "Anna", 30));
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.Server;
        (saved.VoiceName, saved.VoiceVolume).ShouldBe(("Anna", 30));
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

        foreach (var words in new[] { "Voice", "Volume", "Anna", "George", "Test voice" }) server.ShouldContain(words);
        setup.ShouldContain("Voice announcements");
    }
}
