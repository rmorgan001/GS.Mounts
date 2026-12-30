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
using System.Net;
using System.Speech.Synthesis;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Sessions;
using GS.Mounts.LocalServer.Voice;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.Pages;
using GS.Mounts.WebUI.ViewModels;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Faults found by the second review of the whole codebase, in the server and pages.</summary>
public sealed class FifthReviewTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private SlotDirectory Directory => new(_h.Slots, _h.Settings);

    // The real panel, with what a test changes about it.
    private sealed class Altered(IMountPanel inner) : IMountPanel
    {
        public Func<MountPanelState, MountPanelState>? Shown { get; set; }
        public ManualResetEventSlim? HoldMoves { get; set; }
        public Exception? SlewRefused { get; set; }
        public ConcurrentQueue<(Axis Axis, double Rate)> Moves { get; } = new();

        public MountPanelState Read() => Shown is null ? inner.Read() : Shown(inner.Read());

        public void MoveAxis(Axis axis, double degreesPerSecond)
        {
            if (degreesPerSecond != 0) HoldMoves?.Wait(TimeSpan.FromSeconds(60));
            Moves.Enqueue((axis, degreesPerSecond));
            inner.MoveAxis(axis, degreesPerSecond);
        }

        public void Slew(EquatorialCoordinates target)
        {
            if (SlewRefused is not null) throw SlewRefused;
            inner.Slew(target);
        }

        // Refused as Slew is: the spiral's points come by here.
        public void SlewKeepingSide(EquatorialCoordinates target)
        {
            if (SlewRefused is not null) throw SlewRefused;
            inner.SlewKeepingSide(target);
        }

        public void SlewToNormalSide() => inner.SlewToNormalSide();
        public bool WouldFlip(EquatorialCoordinates target) => inner.WouldFlip(target);
        public void Connect() => inner.Connect();
        public void Disconnect() => inner.Disconnect();
        public void SetTracking(bool on) => inner.SetTracking(on);
        public void SetTrackingRate(TrackingRate rate) => inner.SetTrackingRate(rate);
        public void Sync(EquatorialCoordinates position) => inner.Sync(position);
        public void Abort() => inner.Abort();
        public void EmergencyStop() => inner.EmergencyStop();
        public long Stops => inner.Stops;
        public void ChoosePark(string? name) => inner.ChoosePark(name);
        public void SaveParkPosition(string? previous, ParkPosition park) => inner.SaveParkPosition(previous, park);
        public void DeleteParkPosition(string name) => inner.DeleteParkPosition(name);
        public void Park() => inner.Park();
        public void Unpark() => inner.Unpark();
        public void SetPark() => inner.SetPark();
        public void FindHome() => inner.FindHome();
        public void AutoHome(int maximumDegrees, int declinationOffsetDegrees) =>
            inner.AutoHome(maximumDegrees, declinationOffsetDegrees);
        public void PulseGuide(GuideDirection direction, int milliseconds, double? degreesPerSecond) =>
            inner.PulseGuide(direction, milliseconds, degreesPerSecond);
    }

    private (MountDashboardViewModel View, Altered Panel) Connected()
    {
        _h.Configure(1, s => s with
        {
            DriverSettings = new JsonObject { ["maximumRate"] = 20, ["acceleration"] = 20 }
        });
        var panel = new Altered(Directory.Panel(1));
        var view = new MountDashboardViewModel(panel);
        view.ConnectCommand.Execute(null);
        view.ErrorMessage.ShouldBeNull();
        return (view, panel);
    }

    // ---- 3: one click, started again while the axis brakes ---------------------------------------------

    private static readonly (Axis Axis, int Sign)[] Up = [(Axis.Axis2, 1)];

    [Fact]
    public async Task A_one_click_move_stays_held_until_its_own_start_has_gone()
    {
        var (view, panel) = Connected();
        view.OneClick = true;
        using var release = new ManualResetEventSlim();
        panel.HoldMoves = release;
        var starting = view.Press(Up);
        // As left by the move before, still braking; then at rest.
        panel.Shown = state => state with { Snapshot = state.Snapshot! with { Slew = SlewState.MoveAxis } };
        view.Refresh();
        panel.Shown = state => state with { Snapshot = state.Snapshot! with { Slew = SlewState.None } };
        view.Refresh();
        panel.Shown = null;

        view.IsLatched(Up).ShouldBeTrue();
        release.Set();
        await starting.WaitAsync(TimeSpan.FromSeconds(30));
        await view.ReleaseMoves().WaitAsync(TimeSpan.FromSeconds(30));

        panel.Moves.Last().ShouldBe((Axis.Axis2, 0));
        SessionHarness.Until(() => !_h.Slots[1].Mount.Layer.Slewing, "the move to stop");
    }

    // ---- 7: a spiral command that is refused -----------------------------------------------------------

    [Theory]
    [InlineData("in at the centre")]
    [InlineData("slew refused")]
    [Trait("Category", "Slow")]
    public void A_refused_spiral_command_leaves_tracking_off(string how)
    {
        var (view, panel) = Connected();
        _h.Slots[1].Command(layer => layer.Tracking = true);
        _h.Slots[1].Command(layer => layer.SlewToCoordinates(new((layer.SiderealTimeHours + 23) % 24, 60)));
        view.Refresh();
        view.SpiralNew();
        view.ErrorMessage.ShouldBeNull();
        _h.Slots[1].Command(layer => layer.Tracking = false);
        view.Refresh();
        if (how == "slew refused") panel.SlewRefused = new InvalidOperationException("past a limit");

        if (how == "slew refused") view.SpiralOut();
        else view.SpiralIn();

        view.ErrorMessage.ShouldNotBeNull();
        _h.Slots[1].Mount.Layer.Tracking.ShouldBeFalse();
    }

    // ---- 8: asleep again while waking ------------------------------------------------------------------

    private sealed class Meanwhile : IKeepAwake
    {
        public Action? OnHold { get; set; }

        public IDisposable Hold(string reason)
        {
            OnHold?.Invoke();
            return new MemoryStream();
        }
    }

    [Fact]
    public async Task A_sleep_that_begins_while_waking_is_still_followed_by_a_wake()
    {
        var awake = new Meanwhile();
        using var slots = new SlotManager(_h.Services with { KeepAwake = awake });
        var session = slots[1];
        session.Connect(1);
        session.Suspend();
        awake.OnHold = session.Suspend;
        await session.ResumeAsync().WaitAsync(TimeSpan.FromSeconds(30));
        awake.OnHold = null;

        session.IsSuspended.ShouldBeTrue();
        var before = session.Mount;
        await session.ResumeAsync().WaitAsync(TimeSpan.FromSeconds(30));

        session.IsSuspended.ShouldBeFalse();
        session.Mount.ShouldNotBeSameAs(before);
    }

    // ---- 4: each announcement at its own volume --------------------------------------------------------

    private static int Loudest(string ssml)
    {
        using var synthesizer = new SpeechSynthesizer();
        using var wave = new MemoryStream();
        synthesizer.SetOutputToWaveStream(wave);
        synthesizer.SpeakSsml(ssml);
        synthesizer.SetOutputToNull();
        var bytes = wave.ToArray();
        var loudest = 0;
        for (var i = 44; i + 1 < bytes.Length; i += 2)
            loudest = Math.Max(loudest, Math.Abs((int)BitConverter.ToInt16(bytes, i)));
        return loudest;
    }

    [Fact]
    public void The_volume_travels_with_the_words()
    {
        using var listing = new SpeechSynthesizer();
        var voice = listing.Voice.Name!;
        const string words = "GS Mount 1, parked & <ready>";

        var loud = Loudest(WindowsSpeech.Ssml(words, voice, "en-US", 100));
        var soft = Loudest(WindowsSpeech.Ssml(words, voice, "en-US", 20));
        var silent = Loudest(WindowsSpeech.Ssml(words, voice, "en-US", 0));

        loud.ShouldBeGreaterThan(1000);
        soft.ShouldBeLessThan(loud * 3 / 4);
        silent.ShouldBeLessThan(50);
    }

    // ---- 5: Register pressed twice ---------------------------------------------------------------------

    private sealed class Profile : IAscomProfile
    {
        public void Register(string progId, string description) { }
        public void Unregister(string progId) { }
        public string? Description(string progId) => null;
    }

    [Fact]
    public void The_dialog_closes_before_the_work_and_a_second_press_reports_nothing()
    {
        var runs = 0;
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => false, _ =>
            {
                runs++;
                return 0;
            }));
        view.OpenRegistration().ShouldBeTrue(view.ErrorMessage);
        view.Chosen = RegistrationNeed.Server;

        var chosen = view.TakeChoice();

        chosen.ShouldBe(RegistrationNeed.Server);
        view.RegisterOpen.ShouldBeFalse();
        view.TakeChoice().ShouldBe(RegistrationNeed.Nothing);
        view.Register().ShouldBeFalse();
        runs.ShouldBe(0);
        view.ErrorMessage.ShouldBeNull();
        view.Run(chosen).ShouldBeTrue(view.ErrorMessage);
        runs.ShouldBe(1);
    }

    // ---- 14: a registration for this user left behind --------------------------------------------------

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void Registering_for_all_removes_this_user_s_own_registration_once_it_has_worked(int code, int removed)
    {
        var removals = 0;
        var setup = new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => false, _ => code,
            removeUserRegistration: () => removals++);

        if (code == 0) setup.RegisterServer();
        else Should.Throw<InvalidOperationException>(setup.RegisterServer);

        removals.ShouldBe(removed);
    }

    // ---- 6: the card as the mount goes -----------------------------------------------------------------

    [Fact]
    public async Task The_Actions_card_draws_nothing_without_a_mount()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, NullLoggerFactory.Instance);
        var view = new MountDashboardViewModel(Directory.Panel(1));
        view.State.Snapshot.ShouldBeNull();

        var drawn = await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<ActionsCard>(
            ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["View"] = view, ["Slot"] = 1, ["Can"] = new MountCapabilities()
            }))).ToHtmlString());

        drawn.ShouldNotContain("card-actions");
    }

    // ---- 9: a motion that failed, seen in its window ---------------------------------------------------

    private sealed class Failing(ISlotDirectory inner) : ISlotDirectory
    {
        public IReadOnlyList<SlotOverview> Overview() => inner.Overview();
        public string? Warning => inner.Warning;
        public IMountPanel Panel(int slot) => new Altered(inner.Panel(slot))
        {
            Shown = state => state with { Failure = "The mount did not reach the target" }
        };

        public void StopAll() => inner.StopAll();
    }

    [Theory]
    [InlineData("/mount/1/actions")]
    [InlineData("/mount/1/hand")]
    public async Task A_window_of_its_own_says_that_a_motion_failed(string path)
    {
        _h.Slots[1].Connect(1);
        var port = TestPort.Next();
        await using var host = await WebUiHost.StartAsync(
            port, new Failing(Directory), _h.Monitor, new CircuitTracker(_h.Clock));
        using var client = new HttpClient { BaseAddress = host.Address };

        var page = WebUtility.HtmlDecode(await client.GetStringAsync(path));

        page.ShouldContain("The mount did not reach the target");
    }

    // ---- 15: one wake, said once -----------------------------------------------------------------------

    private sealed class Events : ISystemEvents
    {
        public event EventHandler<string>? Ending;
        public event EventHandler? Suspending;
        public event EventHandler? Resumed;
        public void Suspend() => Suspending?.Invoke(this, EventArgs.Empty);
        public void Resume() => Resumed?.Invoke(this, EventArgs.Empty);
        public void End() => Ending?.Invoke(this, "");
    }

    [Fact]
    public void Two_resume_events_for_one_sleep_are_logged_once()
    {
        using var lifetime = new ServerLifetime(_h.Clock, false, () => false, () => null, () => { });
        var events = new Events();
        using var safety = new SafetyHandlers(events, _h.Slots, lifetime, _h.Monitor);

        events.Suspend();
        events.Resume();
        events.Resume();
        events.Suspend();
        events.Resume();

        _h.Monitor.Entries.Count(e => e.Message.Contains("has woken")).ShouldBe(2);
    }
}
