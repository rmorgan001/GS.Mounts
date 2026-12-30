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
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>A mount panel that can be held up or told to answer differently.</summary>
public class MeddledPanel : DispatchProxy
{
    private IMountPanel _inner = null!;

    public Action<string, object?[]>? Before { get; set; }

    public Func<MountPanelState, MountPanelState>? Report { get; set; }

    public static (IMountPanel Panel, MeddledPanel Meddle) Around(IMountPanel inner)
    {
        var panel = Create<IMountPanel, MeddledPanel>();
        var meddle = (MeddledPanel)(object)panel;
        meddle._inner = inner;
        return (panel, meddle);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        Before?.Invoke(targetMethod!.Name, args ?? []);
        try
        {
            var result = targetMethod!.Invoke(_inner, args);
            return result is MountPanelState state && Report is { } report ? report(state) : result;
        }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }
}

/// <summary>What the review of 2026-11-28 found.</summary>
public sealed class ThirdReviewTests : IDisposable
{
    private static readonly (Axis, int)[] Up = [(Axis.Axis2, 1)];

    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    private void Quick(Func<SlotSettings, SlotSettings>? change = null) => _h.Configure(1, s =>
    {
        var quick = s with { DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 } };
        return change?.Invoke(quick) ?? quick;
    });

    private bool Slewing => _h.Slots[1].Mount.Layer.Slewing;

    // ---- A stop stops what was already asked for -------------------------------------------------------

    [Theory]
    [InlineData("abort")]
    [InlineData("stop all")]
    public async Task A_move_waiting_its_turn_does_not_start_after_a_stop(string how)
    {
        Quick();
        var (panel, meddle) = MeddledPanel.Around(Directory.Panel(1));
        var view = new MountDashboardViewModel(panel) { OneClick = true };
        view.ConnectCommand.Execute(null);
        using var held = new ManualResetEventSlim();
        using var reached = new ManualResetEventSlim();
        meddle.Before = (method, args) =>
        {
            // The first stop of the axis waits, as a mount does while an axis brakes.
            if (method != "MoveAxis" || (double)args[1]! != 0 || reached.IsSet) return;
            reached.Set();
            held.Wait(TimeSpan.FromSeconds(60));
        };
        await view.Press(Up);
        var stopping = view.Press(Up);
        reached.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
        var starting = view.Press(Up);

        if (how == "abort") view.AbortCommand.Execute(null);
        else _h.Slots[1].EmergencyStop();
        held.Set();
        await Task.WhenAll(stopping, starting).WaitAsync(TimeSpan.FromSeconds(30));
        // The first press's move has to brake, for as long as that takes here: what is looked for is that nothing
        // starts once it has. Both presses are done by now, so a move the second had started would keep the mount
        // from coming to rest, and this wait would not end.
        SessionHarness.Until(() => !Slewing, "the first move to stop");

        Slewing.ShouldBeFalse();
        view.IsLatched(Up).ShouldBeFalse();
    }

    [Fact]
    public async Task A_repeating_pulse_does_not_go_out_after_a_stop_from_elsewhere()
    {
        Quick();
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.ConnectCommand.Execute(null);
        view.ToggleTrackingCommand.Execute(null);
        var repeating = view.StartPulses(GuideDirection.North);
        SessionHarness.Until(() => !_h.Monitor.Pulses.IsEmpty, "a pulse");

        // Another page's Abort leaves tracking on, so a pulse would be accepted.
        Directory.Panel(1).Abort();

        await repeating.WaitAsync(TimeSpan.FromSeconds(30));
    }

    // ---- Parking ---------------------------------------------------------------------------------------

    private static ParkPosition Park(string name, double one, double two) => new(name, new AxisPosition(one, two));

    private IMountPanel Parking()
    {
        _h.Configure(1, s => s with
        {
            Park = s.Park with { Positions = [Park("Far", -90, 10), Park("Other", 80, 80)], Name = "Far" }
        });
        var panel = Directory.Panel(1);
        panel.Connect();
        panel.Park();
        SessionHarness.Until(() => Slewing, "the park to begin");
        return panel;
    }

    [Fact]
    public void The_position_being_parked_at_cannot_be_changed_or_removed_on_the_way()
    {
        var panel = Parking();

        Should.Throw<SettingsException>(() => panel.SaveParkPosition("Far", Park("Far", 0, 0)))
            .Message.ShouldContain("slewing");
        Should.Throw<SettingsException>(() => panel.DeleteParkPosition("Far")).Message.ShouldContain("slewing");
        var setup = new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers);
        Should.Throw<SettingsException>(() => setup.Save(1, slot => slot with
        {
            Park = slot.Park with { Name = "Other" }
        })).Message.ShouldContain("slewing");

        // Another position is nobody's concern.
        Should.NotThrow(() => panel.SaveParkPosition("Other", Park("Other", 70, 70)));
        panel.Abort();
    }

    [Fact]
    public void Set_park_here_on_a_parked_mount_says_why_not()
    {
        Quick();
        var panel = Directory.Panel(1);
        panel.Connect();
        panel.Park();
        SessionHarness.Until(() => _h.Slots[1].Mount.Layer.AtPark && !Slewing, "the park");

        Should.Throw<SettingsException>(() => panel.SetPark()).Message.ShouldContain("Unpark");
    }

    [Fact]
    public void Set_park_here_leaves_an_old_default_of_any_case_alone()
    {
        _h.Configure(1, s => s with { Park = s.Park with { Positions = [Park("default", 10, 10)] } });
        var panel = Directory.Panel(1);
        panel.Connect();

        panel.SetPark();

        var park = _h.Settings.GetSlot(1).Park;
        park.Positions.Select(p => p.Name).ShouldBe(["Default1", "Default2"]);
        park.Positions[0].Position.ShouldBe(new AxisPosition(10, 10));
        park.Positions[1].Position.ShouldNotBe(new AxisPosition(10, 10));
        park.Name.ShouldBe("Default2");
    }

    // ---- Out-of-date positions -------------------------------------------------------------------------

    [Fact]
    public void An_out_of_date_position_is_not_taken_for_a_park_position_or_a_spirals_centre()
    {
        _h.Configure(1);
        var (panel, meddle) = MeddledPanel.Around(Directory.Panel(1));
        panel.Connect();
        meddle.Report = state => state with { Stale = true };
        var parks = new ParkViewModel(panel);
        parks.Add();

        parks.UseCurrent();
        parks.ErrorMessage.ShouldNotBeNull().ShouldContain("out of date");
        parks.Edit!.Axis1.ShouldBeEmpty();

        var view = new MountDashboardViewModel(panel);
        view.SpiralNew();
        view.ErrorMessage.ShouldNotBeNull().ShouldContain("out of date");
        view.SpiralPoint(0).ShouldBeNull();
    }

    // A command that waits for the mount must not hold up the page's drawing, or its Abort.
    [Fact]
    public async Task The_spiral_can_be_drawn_while_one_of_its_slews_is_being_sent()
    {
        _h.Configure(1);
        var (panel, meddle) = MeddledPanel.Around(Directory.Panel(1));
        panel.Connect();
        var view = new MountDashboardViewModel(panel) { SpiralLimits = false };
        view.SpiralNew();
        using var held = new ManualResetEventSlim();
        using var reached = new ManualResetEventSlim();
        meddle.Before = (method, _) =>
        {
            if (method != nameof(IMountPanel.SlewKeepingSide)) return;
            reached.Set();
            held.Wait(TimeSpan.FromSeconds(90));
        };
        var sending = Task.Run(view.SpiralOut);
        reached.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();

        // The slew is held for far longer than the drawing is given, so a slow computer is not taken for a page held up.
        var drawing = Task.Run(() => (view.SpiralStateOf(0), view.SpiralDistanceDegrees, view.SpiralPoint(1)));
        var drawn = await Task.WhenAny(drawing, Task.Delay(TimeSpan.FromSeconds(30))) == drawing;
        held.Set();
        await sending;

        drawn.ShouldBeTrue();
    }

    // ---- GPS and coordinates ---------------------------------------------------------------------------

    private sealed class SlowReceiver : IGpsReader
    {
        public ConcurrentQueue<TaskCompletionSource<GpsFix>> Reads { get; } = new();

        public IReadOnlyList<string> Ports() => ["COM1"];

        // Gives up only when it next looks, as a serial read does.
        public Task<GpsFix> ReadAsync(GpsRequest request, CancellationToken cancellationToken)
        {
            var read = new TaskCompletionSource<GpsFix>();
            Reads.Enqueue(read);
            return read.Task;
        }
    }

    [Fact]
    public async Task GPS_reopened_at_once_reads_afresh_and_ignores_the_read_given_up()
    {
        var receiver = new SlowReceiver();
        var gps = new GpsViewModel(receiver);
        gps.Open();
        var first = gps.RetrieveAsync();
        gps.Close();
        gps.Open();
        gps.Busy.ShouldBeFalse();

        var second = gps.RetrieveAsync();
        var reads = receiver.Reads.ToArray();
        reads.Length.ShouldBe(2);
        var old = new GpsFix("$GPGGA", 1, 1, 1, DateTime.UnixEpoch, DateTime.UnixEpoch);
        reads[0].SetResult(old);
        await first;

        gps.Fix.ShouldBeNull();
        gps.Busy.ShouldBeTrue();
        reads[1].SetResult(old with { LatitudeDeg = 2 });
        await second;
        gps.Fix.ShouldNotBeNull().LatitudeDeg.ShouldBe(2);
    }

    [Fact]
    public void Coordinates_wrap_instead_of_showing_24_hours_or_360_degrees()
    {
        var snapshot = new MountSnapshot(
            1, 0, 0, DateTime.UnixEpoch, default, default, new(23.9999999999, 0), new(359.9999999999, 0),
            23.9999999999, PierSide.East, false, TrackingRate.Sidereal, 0, 0, SlewState.None, false, false, false,
            false, LinkState.Connected, null);
        var view = new CoordinateBarViewModel();

        var shown = view.Coordinates(snapshot).ToDictionary(c => c.Label, c => c.Value);

        shown["Ra"].ShouldBe("00h 00:00.00");
        shown["Lst"].ShouldBe("00h 00:00.00");
        shown["Az"].ShouldBe("00° 00:00.00");
        view.ToggleRa();
        view.Coordinates(snapshot)[0].Value.ShouldBe("00° 00:00.00");
    }

    // ---- Voice -----------------------------------------------------------------------------------------

    private sealed class Stuck : ISpeech
    {
        public ManualResetEventSlim Release { get; } = new();

        /// <summary>It was waited on for the whole time it stays stuck: whoever asked was held up by it.</summary>
        public volatile bool WaitedOut;

        public IReadOnlyList<string> Voices() => [];

        public void Say(string text, string voice, int volume)
        {
            // Once is enough to show it: the rest are not waited for as well.
            if (!WaitedOut && !Release.Wait(TimeSpan.FromSeconds(60))) WaitedOut = true;
        }
    }

    [Fact]
    public void A_stuck_sound_system_holds_up_nothing()
    {
        _h.Configure(1, s => s with { Voice = true });
        var speech = new Stuck();
        var voice = new VoiceAnnouncer(_h.Settings, speech, _h.Monitor);

        for (var i = 0; i < 40; i++) voice.Say(1, MountAnnouncement.Stop);

        // No time is measured: all forty are back while the sound system is still stuck on the first.
        speech.WaitedOut.ShouldBeFalse("an announcement waited for the sound system");
        speech.Release.Set();
    }

    [Theory]
    [InlineData("", "Anna")]
    [InlineData("George", "George")]
    [InlineData("Removed", "Anna")]
    public void The_usual_voice_speaks_for_none_chosen_or_one_that_has_gone(string wanted, string chosen) =>
        WindowsSpeech.Choose(wanted, ["Anna", "George"], usual: "Anna").ShouldBe(chosen);
}
