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

/// <summary>What is said at the start of each of a mount's announcements.</summary>
public sealed class VoicePrefixTests : IDisposable
{
    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();

        public IReadOnlyList<string> Voices() => ["Anna"];

        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
    }

    private readonly Speaker _speaker = new();
    private readonly SessionHarness _h = new();
    private readonly SlotManager _slots;

    public VoicePrefixTests()
    {
        var voice = new VoiceAnnouncer(_h.Settings, _speaker, _h.Monitor);
        _slots = new SlotManager(_h.Services with { Voice = voice });
        _h.Configure(3, s => s with { Voice = true });
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private SlotSetup Setup => new(_slots, _h.Settings, _h.Services.Drivers);

    private SlotSetupViewModel View() => new(Setup, 3, speech: _speaker);

    private string Heard()
    {
        SessionHarness.Until(() => !_speaker.Said.IsEmpty, "something to be said");
        return _speaker.Said.Last();
    }

    [Theory]
    [InlineData(null, "3, synced")]
    [InlineData("Big scope", "Big scope, synced")]
    [InlineData("  Roof  ", "Roof, synced")]
    [InlineData("", "synced")]
    [InlineData("   ", "synced")]
    public void Each_announcement_begins_with_the_prefix(string? prefix, string heard)
    {
        _h.Settings.UpdateSlot(3, s => s with { VoicePrefix = prefix });

        _slots[3].Announce(MountAnnouncement.Synced);

        Heard().ShouldBe(heard);
    }

    [Fact]
    public void Speaking_while_using_the_phone_is_kept_as_it_was_set_on_the_setup_page()
    {
        var view = View();
        view.VoiceWhenPhoneOnly.ShouldBeTrue();
        view.VoiceWhenPhoneOnly = false;
        view.Save();
        _h.Settings.GetSlot(3).VoiceWhenPhoneOnly.ShouldBeFalse();

        var again = View();
        again.VoiceWhenPhoneOnly.ShouldBeFalse();
        again.Save();
        _h.Settings.GetSlot(3).VoiceWhenPhoneOnly.ShouldBeFalse();
    }

    [Fact]
    public void It_may_be_twenty_characters_and_no_more()
    {
        _h.Settings.UpdateSlot(3, s => s with { VoicePrefix = new string('a', 20) });

        Should.Throw<SettingsException>(
            () => _h.Settings.UpdateSlot(3, s => s with { VoicePrefix = new string('a', 21) }))
            .Message.ShouldContain("20");
    }

    // Left showing the number, nothing is chosen: the settings copied to another mount give that mount's number.
    [Fact]
    public void The_box_starts_with_the_number_which_is_not_saved_as_a_choice()
    {
        var view = View();
        view.VoicePrefix.ShouldBe("3");

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(3).VoicePrefix.ShouldBeNull();
    }

    [Theory]
    [InlineData(" Roof ", "Roof")]
    [InlineData("", "")]
    public void What_is_typed_is_saved_blank_included(string typed, string saved)
    {
        var view = View();
        view.VoicePrefix = typed;

        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.GetSlot(3).VoicePrefix.ShouldBe(saved);
        View().VoicePrefix.ShouldBe(saved);
    }

    [Theory]
    [InlineData("Roof", "Roof, voice active")]
    [InlineData("", "voice active")]
    public void Test_voice_uses_the_box_before_it_is_saved(string typed, string heard)
    {
        var view = View();
        view.VoicePrefix = typed;

        view.TryVoice(view.Spoken("{0}, {1}", "voice active"));

        _speaker.Said.Last().ShouldBe(heard);
    }

    [Fact]
    public async Task The_Voice_section_has_the_box()
    {
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new SlotDirectory(_slots, _h.Settings), _h.Monitor, new CircuitTracker(_h.Clock), Setup);
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/mount/3/setup"));

        var voice = Regex.Matches(page, "<section[^>]*>(.*?)</section>", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value).Single(c => c.Contains("Voice</h3>"));
        var box = Regex.Match(voice, "<label[^>]*>\\s*Prefix\\s*(<input [^>]*>)").Groups[1].Value;
        box.ShouldContain("maxlength=\"20\"");
        box.ShouldContain("value=\"3\"");
    }
}
