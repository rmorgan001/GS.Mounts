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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by the review of the whole codebase, in what the server does.</summary>
public sealed class FourthReviewServerTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private MountSession Connected(int slot = 1, Func<SlotSettings, SlotSettings>? change = null)
    {
        _h.Configure(slot, change);
        _h.Slots[slot].Connect(1);
        return _h.Slots[slot];
    }

    // ---- 5: waking -------------------------------------------------------------------------------------

    [Theory]
    [InlineData(4, "suspend")]
    [InlineData(7, "resume")]
    [InlineData(18, "resume")] // woken with nobody there: the only event Windows then sends
    [InlineData(10, null)]
    public void Windows_power_events_are_told_apart(int code, string? meaning)
    {
        var seen = new List<string>();

        WindowsEvents.Power(code, () => seen.Add("suspend"), () => seen.Add("resume"));

        seen.ShouldBe(meaning is null ? [] : [meaning]);
    }

    [Fact]
    public async Task A_second_wake_event_changes_nothing()
    {
        var session = Connected();
        session.Suspend();
        await session.ResumeAsync().WaitAsync(TimeSpan.FromSeconds(30));
        session.IsSuspended.ShouldBeFalse();
        session.Command(layer => layer.Tracking = true);
        var mount = session.Mount;

        await session.ResumeAsync().WaitAsync(TimeSpan.FromSeconds(30));

        session.Mount.ShouldBeSameAs(mount);
        session.Mount.Layer.Tracking.ShouldBeTrue();
    }

    // The registration is with Windows itself, and the server cannot start if it is refused.
    [Fact]
    public void Power_events_can_be_listened_for_here()
    {
        using var events = new WindowsEvents();

        Should.NotThrow(events.Start);
    }

    // ---- 9: a slower simulator -------------------------------------------------------------------------

    [Fact]
    public void Slew_times_follow_the_mount_s_own_speed()
    {
        var session = Connected(change: s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 1, ["acceleration"] = 0.5 }
        });
        var options = session.Mount.Layer.Options;

        options.MaximumAxisRate.ShouldBe(1);
        options.Slew.RateDegreesPerSecond.ShouldBe(1);
        options.Slew.AccelerationDegreesPerSecondSquared.ShouldBe(0.5);
    }

    // ---- 11 and 12: settings under a connected mount ---------------------------------------------------

    private static SlotSettings Fork(SlotSettings s) =>
        s with { DriverSettings = new JsonObject { ["mountType"] = "Polar" } };

    [Fact]
    public void A_site_across_the_equator_leaves_the_park_position_in_use_alone()
    {
        var session = Connected(change: Fork);
        var before = session.Mount.Layer.Options.ParkPosition;

        _h.Settings.UpdateSlot(1, s => s with { Site = new ObservingSite(-33, 0, 0) });

        // What is saved reaches a mount at rest as it is saved, on the thread that saves it: had the site reached this
        // one, it would show by now, and no wait is needed to see that it has not.
        session.Mount.Layer.Options.ParkPosition.ShouldBe(before);
        session.Mount.Layer.Options.Site.LatitudeDegrees.ShouldBe(51.5);
    }

    [Fact]
    public void Limits_saved_while_the_site_is_blank_still_apply()
    {
        var session = Connected();

        _h.Settings.UpdateSlot(1, s => s with { Site = null, Limits = new LimitSettings(30, 20, 20) });

        SessionHarness.Until(
            () => session.Mount.Layer.Options.MinimumAltitudeDegrees == 30, "the new horizon limit");
        session.Mount.Layer.Options.Site.LatitudeDegrees.ShouldBe(51.5);
    }

    // ---- 13: a save and a park at the same moment ------------------------------------------------------

    private sealed class Overtaken(ISlotSetup inner, Action meanwhile) : ISlotSetup
    {
        public IReadOnlyList<DriverChoice> Drivers => inner.Drivers;
        public SlotSettings Get(int slot) => inner.Get(slot);
        public bool IsConnected(int slot) => inner.IsConnected(slot);

        public void Save(int slot, Func<SlotSettings, SlotSettings> change)
        {
            meanwhile();
            inner.Save(slot, change);
        }
    }

    [Fact]
    public void A_park_that_lands_as_the_page_saves_is_kept()
    {
        _h.Configure(1);
        var view = new SlotSetupViewModel(new Overtaken(
            new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers),
            () => _h.Settings.UpdateSlot(1, s => s with { Park = s.Park with { AtPark = true } })), 1);
        view.DisplayName = "Renamed";

        view.Save().ShouldBeTrue(view.ErrorMessage);

        var saved = _h.Settings.GetSlot(1);
        saved.DisplayName.ShouldBe("Renamed");
        saved.Park.AtPark.ShouldBeTrue();
    }

    // ---- 14: STOP ALL ----------------------------------------------------------------------------------

    [Fact]
    public void One_mount_that_fails_does_not_spare_the_others_from_STOP_ALL()
    {
        for (var slot = 1; slot <= 6; slot++)
        {
            Connected(slot).Command(layer => layer.MoveAxis(Axis.Axis1, 1));
        }
        _h.Slots[1].Mount.Layer.Commanded += (_, _) => throw new InvalidOperationException("broken");

        Should.NotThrow(() => _h.Slots.EmergencyStopAll());

        foreach (var session in _h.Slots.Sessions) session.Mount.Layer.Slewing.ShouldBeFalse();
        _h.Monitor.Entries.ShouldContain(e => e.Type == MonitorType.Error && e.Message.Contains("broken"));
    }

    // ---- 15: SetPark while parked ----------------------------------------------------------------------

    [Fact]
    public async Task SetPark_on_a_parked_mount_is_refused()
    {
        var session = Connected();
        await session.Command(layer => layer.Park()).WaitAsync(TimeSpan.FromSeconds(60));

        Should.Throw<MountParkedException>(() => session.Command(layer => layer.SetPark()));
    }

    // ---- 16: a client arriving as the server leaves ----------------------------------------------------

    [Fact]
    public void An_object_made_as_an_unused_server_decides_to_exit_keeps_it_running()
    {
        using var lifetime = new ServerLifetime(_h.Clock, true, () => false, () => null, () => { });
        lifetime.ObjectCreated();
        lifetime.ObjectReleased();
        lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
        lifetime.ObjectCreated(); // before the class objects were suspended

        lifetime.ConfirmShutdown().ShouldBeFalse();

        lifetime.ShutdownRequested.IsSet.ShouldBeFalse();
        lifetime.ObjectReleased();
        lifetime.ConfirmShutdown().ShouldBeTrue();
    }

    [Fact]
    public void A_shutdown_asked_for_goes_ahead_whoever_is_connected()
    {
        using var lifetime = new ServerLifetime(_h.Clock, true, () => false, () => null, () => { });
        lifetime.ObjectCreated();

        lifetime.RequestShutdown();

        lifetime.ConfirmShutdown().ShouldBeTrue();
    }

    // ---- 20 and 25: announcements ----------------------------------------------------------------------

    private sealed class Speaker : ISpeech
    {
        public ConcurrentQueue<string> Said { get; } = new();
        public IReadOnlyList<string> Voices() => [];
        public void Say(string text, string voice, int volume) => Said.Enqueue(text);
    }

    [Fact]
    public void Announcements_are_in_the_language_the_server_is_using()
    {
        var speaker = new Speaker();
        _h.Configure(1, s => s with { Voice = true });
        var voice = new VoiceAnnouncer(_h.Settings, speaker, _h.Monitor, () => "de-DE");

        voice.Say(1, MountAnnouncement.Parked);

        var german = new System.Resources.ResourceManager(typeof(GS.Mounts.Localization.Strings))
            .GetString("SayParked", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))!;
        SessionHarness.Until(() => speaker.Said.Count > 0, "the announcement");
        speaker.Said.Single().ShouldContain(string.Format(german, "Default"));
    }
}
