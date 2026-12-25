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
using System.Text.RegularExpressions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Whether the server's computer speaks while only the phone is connected to a mount.</summary>
public sealed class VoicePhoneTests : IDisposable
{
    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();

        public IReadOnlyList<string> Voices() => ["Anna"];

        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
    }

    private const string ConnectedOf3 = "3, connected", SyncedOf3 = "3, synced";

    private readonly Speaker _speaker = new();
    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;

    public VoicePhoneTests()
    {
        var voice = new VoiceAnnouncer(_h.Settings, _speaker, _h.Monitor);
        _slots = new SlotManager(_h.Services with { Voice = voice });
        voice.Watch(_slots);
        _h.Configure(3, s => s with { Voice = true });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    [Fact]
    public void It_speaks_for_the_phone_by_default_and_is_quiet_when_that_is_turned_off()
    {
        new SlotSettings { Slot = 1 }.VoiceWhenPhoneOnly.ShouldBeTrue();
        _slots[3].Connect(MountPanel.PhoneClient);

        _slots[3].Announce(MountAnnouncement.Synced);
        // Connecting is announced too, and speech is queued: wait for this one, so that nothing is still to come.
        SessionHarness.Until(() => _speaker.Said.Any(s => s.Contains("synced")), "the phone's announcement");

        _speaker.Said.Clear();
        _h.Settings.UpdateSlot(3, s => s with { VoiceWhenPhoneOnly = false });
        _slots[3].Announce(MountAnnouncement.Synced);

        // An ASCOM program being there as well makes no difference.
        _slots[3].Connect(1);
        _slots[3].Announce(MountAnnouncement.Synced);

        // With the desktop connected as well, it speaks again.
        _slots[3].Connect(MountPanel.Client);
        _slots[3].Announce(MountAnnouncement.Synced);
        SessionHarness.Until(() => !_speaker.Said.IsEmpty, "the announcement with the desktop there");
        // What is said is said in the order it was asked for, so either of the two before would have been said before
        // this one, and would be here with it. No wait of any length shows that nothing is still to come.
        _speaker.Said.ShouldBe([SyncedOf3]);
    }

    // The phone opening and closing the mount is the phone in use, though it is not yet or no longer counted as a client.
    [Fact]
    public void The_phone_connecting_and_disconnecting_is_quiet_when_that_is_turned_off()
    {
        _h.Settings.UpdateSlot(3, s => s with { VoiceWhenPhoneOnly = false });

        _slots[3].Connect(MountPanel.PhoneClient);
        _slots[3].Disconnect(MountPanel.PhoneClient);

        // The desktop's own are still said: its connecting, and something only it does, which tells the two apart.
        _slots[3].Connect(MountPanel.Client);
        _slots[3].Announce(MountAnnouncement.Synced);
        SessionHarness.Until(() => _speaker.Said.Contains(SyncedOf3), "the desktop's announcements");
        // What is said is said in the order it was asked for, so the phone's connecting and disconnecting would have
        // been said before these, and would be here with them.
        _speaker.Said.ShouldBe([ConnectedOf3, SyncedOf3]);
    }
}
