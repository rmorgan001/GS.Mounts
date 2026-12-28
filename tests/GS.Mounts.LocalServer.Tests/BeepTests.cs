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
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>GSServer's beep when a slew is complete, kept for the whole server.</summary>
public sealed class BeepTests : IDisposable
{
    private sealed class Beeper : IBeeper
    {
        public ConcurrentQueue<(int Frequency, int Milliseconds)> Beeps { get; } = new();

        public void Beep(int frequency, int milliseconds) => Beeps.Enqueue((frequency, milliseconds));
    }

    private sealed class Profile : IAscomProfile
    {
        public string? Description(string progId) => null;

        public void Register(string progId, string description)
        {
        }

        public void Unregister(string progId)
        {
        }
    }

    private readonly SessionHarness _h = new();
    private readonly Beeper _beeper = new();
    private readonly VoiceAnnouncer _voice;
    private readonly SlotManager _slots;

    public BeepTests()
    {
        _voice = new VoiceAnnouncer(_h.Settings, new Mute(), _h.Monitor, beeper: _beeper);
        _slots = new SlotManager(_h.Services with { Voice = _voice });
        _h.Configure(1);
    }

    public void Dispose()
    {
        _slots.Dispose();
        _h.Dispose();
    }

    private sealed class Mute : ISpeech
    {
        public IReadOnlyList<string> Voices() => [];

        public void Say(string text, string voice, int volume)
        {
        }
    }

    private void Slew()
    {
        _slots[1].Connect(1);
        _slots[1].Command(layer => layer.Tracking = true);
        _voice.Watch(_slots);
        var now = _slots[1].Mount.State.Read().RaDec;
        _slots[1].Command(layer => _ = layer.SlewToCoordinatesAsync(
            new EquatorialCoordinates((now.RightAscensionHours + 23.8) % 24, 60)));
    }

    [Fact]
    public void The_usual_beep_is_off_at_GSServer_s_pitch_and_length()
    {
        var server = new ServerSettings();

        (server.AllowBeeps, server.BeepFrequency, server.BeepDuration).ShouldBe((false, 800, 200));
    }

    [Theory]
    [InlineData(36, false)]
    [InlineData(37, true)]
    [InlineData(32767, true)]
    [InlineData(32768, false)]
    public void The_pitch_is_37_to_32767_hertz(int frequency, bool allowed)
    {
        SettingsValidator.Check(new ServerSettings { BeepFrequency = frequency })
            .Any(p => p.Path == "beepFrequency").ShouldBe(!allowed);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(5000, true)]
    [InlineData(5001, false)]
    public void The_length_is_0_to_5000_milliseconds(int milliseconds, bool allowed)
    {
        SettingsValidator.Check(new ServerSettings { BeepDuration = milliseconds })
            .Any(p => p.Path == "beepDuration").ShouldBe(!allowed);
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void A_slew_that_completes_beeps_once_with_the_voice_off()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { AllowBeeps = true, BeepFrequency = 900, BeepDuration = 150 });
        Slew();

        SessionHarness.Until(() =>
        {
            _voice.Watch(_slots);
            return !_beeper.Beeps.IsEmpty;
        }, "a beep", 30);
        _voice.Watch(_slots);

        _beeper.Beeps.ToArray().ShouldBe([(900, 150)]);
    }

    // How fast the simulated mount slews: it sets how long the slew of these tests takes.
    private void Speed(double degreesASecond) => _h.Configure(1, s => s with
    {
        DriverSettings = new JsonObject { ["maximumRate"] = degreesASecond, ["acceleration"] = 20 }
    });

    private SlewState SlewNow => _slots[1].Mount.State.Current.Slew;

    [Fact]
    public void A_slew_that_is_aborted_does_not_beep_even_with_the_voice_off()
    {
        _h.Settings.UpdateServer(_h.Settings.Server with { AllowBeeps = true, BeepFrequency = 900, BeepDuration = 150 });
        // A minute of slewing: it is aborted, so it costs nothing, and is not over before it has been looked at.
        Speed(0.5);
        Slew();
        SessionHarness.Until(() => SlewNow == SlewState.RaDec, "the slew to be read");
        _voice.Watch(_slots);
        // Still under way after that look, so the look saw it.
        SlewNow.ShouldBe(SlewState.RaDec);

        _slots[1].Command(layer => layer.AbortSlew());
        SessionHarness.Until(() => SlewNow == SlewState.None, "the mount to come to rest");
        // The look that finds it at rest is the one that would beep, and it beeps before it returns.
        _voice.Watch(_slots);

        _beeper.Beeps.ShouldBeEmpty();
    }

    [Fact]
    public void Nothing_beeps_while_beeps_are_not_allowed()
    {
        // The mount's voice is on, so the slew is followed to its end and only the setting keeps the beep back.
        Speed(20);
        _h.Settings.UpdateSlot(1, s => s with { Voice = true });
        Slew();

        SessionHarness.Until(() =>
        {
            _voice.Watch(_slots);
            return _h.Monitor.Entries.Any(
                e => e.Message.StartsWith("Voice: SlewComplete said", StringComparison.Ordinal));
        }, "the slew to be said to be complete");

        // A beep comes with those words, in the same look: none was made.
        _beeper.Beeps.ShouldBeEmpty();
    }

    [Fact]
    public void The_settings_page_keeps_them()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));
        view.AllowBeeps.ShouldBeFalse();
        (view.BeepFrequency, view.BeepDuration).ShouldBe(("800", "200"));

        view.AllowBeeps = true;
        (view.BeepFrequency, view.BeepDuration) = ("1000", "300");
        view.Save().ShouldBeTrue(view.ErrorMessage);

        var server = _h.Settings.Server;
        (server.AllowBeeps, server.BeepFrequency, server.BeepDuration).ShouldBe((true, 1000, 300));
    }

    [Fact]
    public void The_settings_page_keeps_the_voice_switch()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));
        view.VoiceOn.ShouldBeTrue();

        view.VoiceOn = false;
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.Server.VoiceOn.ShouldBeFalse();
    }

    [Fact]
    public void A_pitch_that_is_not_a_number_is_refused()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));
        view.BeepFrequency = "high";

        view.Save().ShouldBeFalse();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("pitch");
    }
}